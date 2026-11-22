using System;
using System.Collections.Generic;
using System.Text;

namespace Testing.Shared.Triage
{
    /// <summary>중복 확인 조회로 얻은 기존 이슈 하나. 읽기 전용 조회로 가져온 값만 담는다.</summary>
    public sealed class JiraCandidate
    {
        public string Key = "";
        public string Summary = "";
        public string Status = "";
        public List<string> Labels = new List<string>();
        public string Updated = "";
        /// <summary>어느 조회 단계(1, 2, 3)에서 나왔는지.</summary>
        public int Stage;
    }

    /// <summary>한 건의 실패에 대한 중복 조회 결과.</summary>
    public sealed class LookupResult
    {
        public List<JiraCandidate> Candidates = new List<JiraCandidate>();
        /// <summary>실제로 실행한 JQL 과 단계. 검토 보고서에 남긴다.</summary>
        public List<string> ExecutedQueries = new List<string>();
        /// <summary>조회 실패 사유. 비어 있으면 정상.</summary>
        public string Error = "";

        public List<string> Keys()
        {
            var keys = new List<string>();
            foreach (var c in Candidates) if (!keys.Contains(c.Key)) keys.Add(c.Key);
            return keys;
        }
    }

    /// <summary>중복 확인 JQL 을 만든다. 설계서 4장의 세 단계. 모든 조회에 프로젝트와 기간(또는 미해결) 조건이 들어간다.</summary>
    public static class DuplicateQueries
    {
        public const int PeriodDays = 180;
        public const int MaxKeywordLength = 80;
        public const int MaxResults = 10;

        /// <summary>1차: 같은 요구사항 ID 라벨이 붙은 미해결 이슈. 요구사항이 없으면 null.</summary>
        public static string ByRequirement(string project, string requirementId)
        {
            if (string.IsNullOrEmpty(requirementId)) return null;
            return "project = " + Key(project) + " AND labels = " + Quote(requirementId) + " AND statusCategory != Done";
        }

        /// <summary>2차: 같은 시험 이름이 언급된 최근 이슈.</summary>
        public static string ByTestName(string project, string testName)
        {
            var text = Sanitize(testName);
            if (text.Length == 0) return null;
            return "project = " + Key(project) + " AND text ~ " + Quote(text) + " AND updated >= -" + PeriodDays + "d";
        }

        /// <summary>3차: 실패 메시지 핵심어가 같은 최근 이슈.</summary>
        public static string BySymptom(string project, string message)
        {
            var keyword = KeywordFrom(message);
            if (keyword == null) return null;
            return "project = " + Key(project) + " AND text ~ " + Quote(keyword) + " AND updated >= -" + PeriodDays + "d";
        }

        /// <summary>메시지 첫 줄에서 JQL 텍스트 검색에 쓸 수 있는 핵심어를 뽑는다. 없으면 null.</summary>
        public static string KeywordFrom(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return null;
            foreach (var raw in message.Split('\n'))
            {
                var line = Sanitize(raw);
                if (line.Length < 3) continue;
                return line.Length <= MaxKeywordLength ? line : line.Substring(0, MaxKeywordLength).TrimEnd();
            }

            return null;
        }

        /// <summary>JQL 텍스트 검색에서 특수 의미를 가진 문자를 공백으로 바꾸고 공백을 정리한다.</summary>
        internal static string Sanitize(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new StringBuilder(text.Length);
            var lastSpace = false;
            foreach (var ch in text)
            {
                var special = "+-&|!(){}[]^~*?\\:\"'/".IndexOf(ch) >= 0 || char.IsControl(ch) || char.IsWhiteSpace(ch);
                if (special)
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

        private static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

        private static string Key(string project)
        {
            if (string.IsNullOrEmpty(project)) throw new ArgumentException("프로젝트 키가 필요하다.", nameof(project));
            foreach (var ch in project)
                if (!(char.IsLetterOrDigit(ch) || ch == '_'))
                    throw new ArgumentException("프로젝트 키에 쓸 수 없는 문자가 있다: " + project, nameof(project));
            return project;
        }
    }

    /// <summary>Jira 검색 응답(JSON)에서 후보 이슈를 읽는다.</summary>
    public static class JiraSearchParser
    {
        /// <summary>응답 형식: { "issues": [ { "key", "fields": { "summary", "status": { "name" }, "labels": [], "updated" } } ] }</summary>
        public static List<JiraCandidate> Parse(string json, int stage)
        {
            object root;
            try { root = Json.Parse(json); }
            catch (JsonParseException e) { throw new TriageInputException("Jira 응답 JSON 을 읽지 못했다: " + e.Message, e); }

            var obj = JsonRead.AsObject(root);
            var issues = obj == null ? null : (obj.TryGetValue("issues", out var v) ? JsonRead.AsArray(v) : null);
            if (issues == null) throw new TriageInputException("Jira 응답에 issues 배열이 없다.");

            var list = new List<JiraCandidate>();
            foreach (var item in issues)
            {
                var issue = JsonRead.AsObject(item);
                if (issue == null || !(issue.TryGetValue("key", out var k) && k is string key) || key.Length == 0) continue;

                var fields = issue.TryGetValue("fields", out var f) ? JsonRead.AsObject(f) : null;
                var c = new JiraCandidate { Key = key, Stage = stage };
                if (fields != null)
                {
                    if (fields.TryGetValue("summary", out var s) && s is string summary) c.Summary = summary;
                    if (fields.TryGetValue("updated", out var u) && u is string updated) c.Updated = updated;
                    if (fields.TryGetValue("status", out var st) && JsonRead.AsObject(st) is Dictionary<string, object> so
                        && so.TryGetValue("name", out var sn) && sn is string statusName) c.Status = statusName;
                    if (fields.TryGetValue("labels", out var l) && JsonRead.AsArray(l) is List<object> labels)
                        foreach (var label in labels) if (label is string text) c.Labels.Add(text);
                }

                list.Add(c);
            }

            return list;
        }
    }

    /// <summary>
    /// 한 건의 실패에 대해 1차, 2차, 3차 순서로 조회한다. 결과가 1건 이상 나오는 첫 단계에서 멈춘다.
    /// 조회 함수(JQL 을 받아 Jira 검색 응답 JSON 을 돌려줌)는 호출하는 쪽이 준다. 이 클래스는 Jira 에 직접 접속하지 않으며 읽기 조회만 요청한다.
    /// </summary>
    public static class DuplicateLookup
    {
        public static LookupResult Find(FailureInput failure, string project, Func<string, string> search)
        {
            if (failure == null) throw new ArgumentNullException(nameof(failure));
            if (search == null) throw new ArgumentNullException(nameof(search));

            var result = new LookupResult();
            var queries = new List<KeyValuePair<int, string>>();
            foreach (var id in failure.RequirementIds)
                queries.Add(new KeyValuePair<int, string>(1, DuplicateQueries.ByRequirement(project, id)));
            queries.Add(new KeyValuePair<int, string>(2, DuplicateQueries.ByTestName(project, failure.Name.Length > 0 ? failure.Name : failure.FullName)));
            queries.Add(new KeyValuePair<int, string>(3, DuplicateQueries.BySymptom(project, failure.Message)));

            var currentStage = 0;
            foreach (var q in queries)
            {
                if (q.Value == null) continue;
                if (q.Key != currentStage)
                {
                    // 앞 단계에서 후보가 나왔으면 다음 단계로 가지 않는다.
                    if (result.Candidates.Count > 0) break;
                    currentStage = q.Key;
                }

                result.ExecutedQueries.Add(q.Key + "차: " + q.Value);
                try
                {
                    var found = JiraSearchParser.Parse(search(q.Value), q.Key);
                    foreach (var c in found)
                    {
                        if (result.Candidates.Count >= DuplicateQueries.MaxResults) break;
                        if (!result.Keys().Contains(c.Key)) result.Candidates.Add(c);
                    }
                }
                catch (Exception e) when (e is TriageInputException || e is InvalidOperationException)
                {
                    result.Error = q.Key + "차 조회 실패: " + e.Message;
                    return result;
                }
            }

            return result;
        }
    }
}
