using System;
using System.Collections.Generic;
using System.Text;

namespace Testing.Shared.Triage
{
    /// <summary>Jira 접근 추상화. 조회는 읽기 전용이고 쓰기는 이슈 생성과 코멘트 둘뿐이다. 실제 구현은 CLI 쪽에 둔다.</summary>
    public interface IJiraGateway
    {
        /// <summary>JQL 조회. Jira 검색 응답 JSON 을 그대로 돌려준다.</summary>
        string Search(string jql);
        List<string> IssueTypeNames(string project);
        string CreateIssue(string project, string issueType, string summary, string description, IList<string> labels, string priority);
        void AddComment(string key, string text);
        string IssueUrl(string key);
    }

    public sealed class PipelineOptions
    {
        public string Project = "";
        /// <summary>true 일 때만 Jira 에 쓴다. 기본은 조회와 보고서까지만.</summary>
        public bool Create;
        /// <summary>분류할 실패 건수 상한. 비용 보호용이다.</summary>
        public int Limit = 20;
        /// <summary>알려진 결함 키(TC ID 또는 시험 전체 이름). 맞는 실패는 분류에서 뺀다.</summary>
        public ICollection<string> KnownDefectKeys = new List<string>();
        /// <summary>설명에 남길 모델 이름과 CI 실행 주소.</summary>
        public string ModelName = "";
        public string RunUrl = "";
    }

    /// <summary>Jira 에 한 일(또는 하지 않은 일) 하나.</summary>
    public sealed class JiraAction
    {
        /// <summary>create, comment, hold(보류), duplicate(이미 생성됨), skip, error</summary>
        public string Type = "";
        public string TestName = "";
        public string Key = "";
        public string Url = "";
        public string Note = "";
    }

    public sealed class PipelineResult
    {
        public FailureExtraction Extraction;
        public List<ReviewItem> Items = new List<ReviewItem>();
        public List<JiraAction> Actions = new List<JiraAction>();
        public List<string> Notes = new List<string>();
    }

    /// <summary>결과 XML 에서 시작해 중복 조회, 모델 분류, 검증, (선택) Jira 반영까지 한 번에 돌린다.</summary>
    public static class TriagePipeline
    {
        public const string AutoLabel = "auto-triage";

        public static PipelineResult Run(string xml, PipelineOptions options, IJiraGateway jira, ITriageModel model)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (model == null) throw new ArgumentNullException(nameof(model));
            if (options.Create && jira == null) throw new ArgumentException("Jira 에 쓰려면 Jira 접속이 필요하다.");

            var result = new PipelineResult { Extraction = FailureExtractor.Extract(xml, options.KnownDefectKeys) };
            var failures = result.Extraction.Failures;
            if (failures.Count > options.Limit)
                result.Notes.Add("실패 " + failures.Count + "건 중 앞의 " + options.Limit + "건만 분류함(상한).");

            for (var i = 0; i < failures.Count && i < options.Limit; i++)
            {
                var failure = failures[i];
                var item = new ReviewItem { Failure = failure };

                if (jira != null) item.Lookup = DuplicateLookup.Find(failure, options.Project, jira.Search);
                else item.Lookup.Error = "Jira 접속 정보 없음. 중복 조회를 하지 않음.";

                var outcome = TriageRunner.Classify(failure, item.Lookup.Candidates, model);
                item.Result = outcome.Result;
                item.UnclassifiedReason = outcome.Reason;
                result.Items.Add(item);

                if (options.Create && item.Result != null)
                    result.Actions.Add(Apply(item, options, jira));
            }

            return result;
        }

        /// <summary>분류 결과 1건을 Jira 에 반영한다. 확신이 낮거나 조회가 실패한 건은 보류한다.</summary>
        internal static JiraAction Apply(ReviewItem item, PipelineOptions options, IJiraGateway jira)
        {
            var r = item.Result;
            var action = new JiraAction { TestName = item.Failure.FullName };

            if (r.Action == TriageValidator.Skip) { action.Type = "skip"; action.Note = "조치 없음"; return action; }
            if (r.Confidence == TriageValidator.Low) { action.Type = "hold"; action.Note = "확신 낮음. 사람 확인 후 반영."; return action; }
            if (item.Lookup.Error.Length > 0) { action.Type = "hold"; action.Note = "중복 조회 실패로 반영하지 않음: " + item.Lookup.Error; return action; }

            try
            {
                if (r.Action == TriageValidator.Comment)
                {
                    var key = r.DuplicateOf[0];
                    jira.AddComment(key, CommentText(item, options));
                    action.Type = "comment"; action.Key = key; action.Url = jira.IssueUrl(key); action.Note = "코멘트 추가";
                    return action;
                }

                var dedupe = DedupeLabel(item.Failure.FullName);
                var existing = JiraSearchParser.Parse(jira.Search("project = " + options.Project + " AND labels = \"" + dedupe + "\""), 0);
                if (existing.Count > 0)
                {
                    action.Type = "duplicate"; action.Key = existing[0].Key; action.Url = jira.IssueUrl(existing[0].Key);
                    action.Note = "같은 시험으로 이미 만든 이슈가 있어 만들지 않음";
                    return action;
                }

                var draft = r.IssueDraft;
                var type = ResolveIssueType(draft.IssueType, jira.IssueTypeNames(options.Project));
                var created = jira.CreateIssue(options.Project, type, r.Summary, DescriptionText(item, options), Labels(item, dedupe), draft.Priority);
                action.Type = "create"; action.Key = created; action.Url = jira.IssueUrl(created);
                action.Note = "이슈 유형 " + type + (!SameIssueType(type, draft.IssueType) ? " (초안 " + draft.IssueType + " 은 프로젝트에 없음)" : "");
                return action;
            }
            catch (Exception e) when (!(e is OutOfMemoryException))
            {
                action.Type = "error"; action.Note = e.Message;
                return action;
            }
        }

        public static string DedupeLabel(string fullName)
        {
            // 같은 시험은 같은 라벨을 받아 재실행해도 이슈가 중복으로 생기지 않게 한다. 해시는 외부 의존 없이 직접 계산한다.
            uint h = 2166136261;
            foreach (var ch in fullName ?? "") { h ^= ch; h *= 16777619; }
            return "triage-" + h.ToString("x8");
        }

        // 한글 Jira 에서는 이슈 유형 이름이 "버그", "작업" 처럼 현지화되어 있어 같은 뜻의 이름을 한 묶음으로 본다.
        private static string TypeGroup(string name)
        {
            var n = (name ?? "").Trim().ToLowerInvariant();
            if (n == "bug" || n == "버그") return "bug";
            if (n == "task" || n == "작업" || n == "태스크") return "task";
            if (n == "story" || n == "스토리") return "story";
            if (n == "epic" || n == "에픽") return "epic";
            return n;
        }

        internal static bool SameIssueType(string a, string b) => TypeGroup(a) == TypeGroup(b);

        internal static string ResolveIssueType(string wanted, IList<string> available)
        {
            foreach (var n in available) if (SameIssueType(n, wanted)) return n;
            foreach (var n in available) if (TypeGroup(n) == "bug") return n;
            foreach (var n in available) if (TypeGroup(n) == "task") return n;
            return available.Count > 0 ? available[0] : wanted;
        }

        internal static List<string> Labels(ReviewItem item, string dedupe)
        {
            var labels = new List<string>();
            void Add(string l) { if (l.Length > 0 && l.IndexOf(' ') < 0 && !labels.Contains(l)) labels.Add(l); }
            foreach (var l in item.Result.IssueDraft.Labels) Add(l);
            Add(AutoLabel);
            foreach (var id in item.Result.RequirementIds) Add(id);
            Add(dedupe);
            return labels;
        }

        internal static string DescriptionText(ReviewItem item, PipelineOptions options)
        {
            var r = item.Result;
            var sb = new StringBuilder();
            sb.Append(r.IssueDraft.Description).Append('\n');
            sb.Append("시험: ").Append(item.Failure.FullName).Append('\n');
            if (item.Failure.Tc.Length > 0) sb.Append("TC: ").Append(item.Failure.Tc).Append('\n');
            if (r.RequirementIds.Count > 0) sb.Append("요구사항: ").Append(string.Join(", ", r.RequirementIds)).Append('\n');
            foreach (var e in r.Evidence) sb.Append("근거 인용: ").Append(e.Replace('\n', ' ')).Append('\n');
            sb.Append("추정 원인: ").Append(r.SuspectedCause).Append('\n');
            sb.Append(Footer(r, options));
            return sb.ToString();
        }

        internal static string CommentText(ReviewItem item, PipelineOptions options)
        {
            var r = item.Result;
            var sb = new StringBuilder();
            sb.Append("같은 문제로 보이는 실패가 다시 확인됨: ").Append(item.Failure.FullName).Append('\n');
            sb.Append(r.Summary).Append('\n');
            foreach (var e in r.Evidence) sb.Append("근거 인용: ").Append(e.Replace('\n', ' ')).Append('\n');
            sb.Append(Footer(r, options));
            return sb.ToString();
        }

        private static string Footer(TriageResult r, PipelineOptions options)
        {
            var sb = new StringBuilder("자동 분류로 작성됨. 분류 ").Append(r.Category).Append(", 확신 ").Append(r.Confidence);
            if (options.ModelName.Length > 0) sb.Append(", 모델 ").Append(options.ModelName);
            if (options.RunUrl.Length > 0) sb.Append(", 실행 ").Append(options.RunUrl);
            return sb.Append(". 사람 검토 필요.").ToString();
        }
    }
}
