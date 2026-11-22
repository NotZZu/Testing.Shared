using System;
using System.Collections.Generic;
using System.Text;

namespace Testing.Shared.Triage
{
    public static class TriageValidator
    {
        public const string Defect = "defect";
        public const string Unknown = "unknown";
        public const string Low = "low";
        public const string Create = "create";
        public const string Comment = "comment";
        public const string Skip = "skip";

        public static readonly string[] Categories = { Defect, "test_error", "environment", "flaky", "known", Unknown };
        public static readonly string[] Confidences = { "high", "medium", Low };
        public static readonly string[] Actions = { Create, Comment, Skip };

        public const int MaxEvidence = 8;
        public const int MaxLabels = 10;

        /// <summary>
        /// 모델이 낸 분류 JSON 을 검사한다. 통과하면 result 에 결과가 담긴다.
        /// 환각 방지: 근거 인용은 입력 본문에, duplicateOf 는 조회 결과에, requirementIds 는 입력 연결 목록에 있어야 한다.
        /// </summary>
        public static ValidationResult Validate(object json, TriageContext context, out TriageResult result)
        {
            var vr = new ValidationResult();
            var c = new Checker(vr);
            result = null;
            if (context == null) throw new ArgumentNullException(nameof(context));

            var root = c.Object(json, "$",
                new[] { "testName", "requirementIds", "category", "confidence", "summary", "evidence", "suspectedCause", "duplicateOf", "action" },
                new[] { "issueDraft" });
            if (root == null) return vr;

            var parsed = new TriageResult();
            var corpus = Normalize(context.Corpus);

            parsed.TestName = c.String(root, "testName", "$");
            if (parsed.TestName != null && !string.IsNullOrEmpty(context.TestName) && parsed.TestName != context.TestName)
                vr.Add("$.testName", "요청한 시험(" + context.TestName + ")과 다르다: " + parsed.TestName);

            parsed.RequirementIds = Strings(c, vr, root, "requirementIds", "$", 0, 20);
            var allowedReq = new HashSet<string>(context.RequirementIds ?? new List<string>());
            for (var i = 0; i < parsed.RequirementIds.Count; i++)
                if (!allowedReq.Contains(parsed.RequirementIds[i]))
                    vr.Add("$.requirementIds[" + i + "]", "입력에 연결되지 않은 요구사항이다: " + parsed.RequirementIds[i]);

            parsed.Category = Enum(c, vr, root, "category", "$", Categories);
            parsed.Confidence = Enum(c, vr, root, "confidence", "$", Confidences);
            parsed.Summary = c.String(root, "summary", "$", 5);
            if (parsed.Summary != null && (parsed.Summary.IndexOf('\n') >= 0 || parsed.Summary.Length > 120))
                vr.Add("$.summary", "한 줄(120자 이하)이어야 한다");
            parsed.SuspectedCause = c.String(root, "suspectedCause", "$", 0);

            parsed.Evidence = Strings(c, vr, root, "evidence", "$", 0, MaxEvidence);
            for (var i = 0; i < parsed.Evidence.Count; i++)
                if (!Contains(corpus, parsed.Evidence[i]))
                    vr.Add("$.evidence[" + i + "]", "입력 본문에 없는 문구다. 제공한 실패 정보에서 글자 그대로 인용해야 한다: \"" + Shorten(parsed.Evidence[i]) + "\"");
            if (parsed.Category == Defect && parsed.Evidence.Count == 0)
                vr.Add("$.evidence", "category 가 defect 이면 근거 인용이 1개 이상 있어야 한다");

            parsed.DuplicateOf = Strings(c, vr, root, "duplicateOf", "$", 0, 10);
            var allowedKeys = new HashSet<string>(context.CandidateKeys ?? new List<string>());
            for (var i = 0; i < parsed.DuplicateOf.Count; i++)
                if (!allowedKeys.Contains(parsed.DuplicateOf[i]))
                    vr.Add("$.duplicateOf[" + i + "]", "조회 결과에 없는 이슈 키다. 제공한 후보에서만 고를 수 있다: " + parsed.DuplicateOf[i]);

            parsed.Action = Enum(c, vr, root, "action", "$", Actions);
            if (parsed.Action == Create && parsed.DuplicateOf.Count > 0)
                vr.Add("$.action", "create 인데 duplicateOf 가 비어 있지 않아 모순이다. 중복이면 comment 나 skip 을 쓴다");
            if (parsed.Action == Comment && parsed.DuplicateOf.Count == 0)
                vr.Add("$.action", "comment 는 코멘트를 달 기존 이슈가 필요하다. duplicateOf 에 후보 키를 넣는다");

            if (root.TryGetValue("issueDraft", out var draft))
            {
                if (parsed.Action != Create)
                    vr.Add("$.issueDraft", "action 이 create 일 때만 쓸 수 있다");
                else
                    parsed.IssueDraft = ReadDraft(c, vr, draft);
            }
            else if (parsed.Action == Create)
            {
                vr.Add("$.issueDraft", "action 이 create 이면 필수 키다");
            }

            if (vr.IsValid) result = parsed;
            return vr;
        }

        private static IssueDraft ReadDraft(Checker c, ValidationResult vr, object draft)
        {
            const string path = "$.issueDraft";
            var o = c.Object(draft, path, new[] { "issueType", "priority", "labels", "description" }, new string[0]);
            if (o == null) return null;

            var d = new IssueDraft
            {
                IssueType = c.String(o, "issueType", path),
                Priority = c.String(o, "priority", path),
                Description = c.String(o, "description", path, 10),
            };
            d.Labels = Strings(c, vr, o, "labels", path, 0, MaxLabels);
            for (var i = 0; i < d.Labels.Count; i++)
                if (d.Labels[i].IndexOf(' ') >= 0)
                    vr.Add(path + ".labels[" + i + "]", "Jira 라벨에는 공백을 쓸 수 없다: " + d.Labels[i]);
            return d;
        }

        private static string Enum(Checker c, ValidationResult vr, Dictionary<string, object> obj, string key, string path, string[] allowed)
        {
            var v = c.String(obj, key, path);
            if (v != null && Array.IndexOf(allowed, v) < 0)
            {
                vr.Add(path + "." + key, "허용값이 아니다(" + string.Join(", ", allowed) + "): " + v);
                return null;
            }

            return v;
        }

        private static List<string> Strings(Checker c, ValidationResult vr, Dictionary<string, object> obj, string key, string path, int min, int max)
        {
            var result = new List<string>();
            var list = c.Array(obj, key, path, min, max);
            if (list == null) return result;

            for (var i = 0; i < list.Count; i++)
            {
                if (list[i] is string s && s.Length > 0) result.Add(s);
                else vr.Add(path + "." + key + "[" + i + "]", "비어 있지 않은 문자열이어야 한다");
            }

            return result;
        }

        /// <summary>공백 차이를 무시하고 비교하도록 정리한다.</summary>
        internal static string Normalize(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new StringBuilder(text.Length);
            var lastSpace = false;
            foreach (var ch in text)
            {
                if (char.IsWhiteSpace(ch))
                {
                    if (!lastSpace && sb.Length > 0) sb.Append(' ');
                    lastSpace = true;
                    continue;
                }

                sb.Append(ch);
                lastSpace = false;
            }

            return sb.ToString().Trim();
        }

        private static bool Contains(string normalizedCorpus, string quote)
        {
            var q = Normalize(quote);
            return q.Length >= 3 && normalizedCorpus.Contains(q);
        }

        private static string Shorten(string s) => s.Length <= 40 ? s : s.Substring(0, 40) + "…";
    }
}
