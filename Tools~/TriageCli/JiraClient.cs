using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading.Tasks;
using System.Text;

namespace Testing.Shared.Triage.Cli
{
    public sealed class JiraException : Exception
    {
        public int StatusCode;
        public JiraException(string message, int statusCode = 0) : base(message) { StatusCode = statusCode; }
    }

    /// <summary>
    /// Jira Cloud REST v3 의 작은 클라이언트. 조회는 읽기 전용이고, 쓰기는 이슈 생성과 코멘트 둘뿐이다.
    /// 이메일과 토큰은 환경 변수에서 받아 인증 헤더에만 쓰며 어떤 출력에도 넣지 않는다.
    /// </summary>
    public sealed class JiraClient : IJiraGateway, IDisposable
    {
        private readonly HttpClient _http;
        private readonly string _baseUrl;
        private readonly string _secret;

        public JiraClient(string baseUrl, string email, string token, HttpMessageHandler handler = null)
        {
            if (string.IsNullOrEmpty(baseUrl)) throw new ArgumentException("Jira 주소가 필요하다.", nameof(baseUrl));
            _baseUrl = baseUrl.TrimEnd('/');
            _secret = token ?? "";
            _http = new HttpClient(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(60) };
            var raw = Convert.ToBase64String(Encoding.UTF8.GetBytes(email + ":" + token));
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", raw);
            _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }

        public string BaseUrl => _baseUrl;

        /// <summary>JQL 조회(읽기). 응답 JSON 을 그대로 돌려준다. 키, 요약, 상태, 라벨, 수정일만 요청한다.</summary>
        public string Search(string jql)
        {
            var url = _baseUrl + "/rest/api/3/search/jql?jql=" + Uri.EscapeDataString(jql)
                      + "&maxResults=" + DuplicateQueries.MaxResults + "&fields=summary,status,labels,updated";
            return Send(HttpMethod.Get, url, null);
        }

        /// <summary>프로젝트에서 쓸 수 있는 이슈 유형 이름 목록(읽기).</summary>
        public List<string> IssueTypeNames(string project)
        {
            var body = Send(HttpMethod.Get, _baseUrl + "/rest/api/3/project/" + Uri.EscapeDataString(project), null);
            var names = new List<string>();
            var root = JsonRead.AsObject(Json.Parse(body));
            if (root != null && root.TryGetValue("issueTypes", out var it) && JsonRead.AsArray(it) is List<object> list)
                foreach (var item in list)
                    if (JsonRead.AsObject(item) is Dictionary<string, object> o && o.TryGetValue("name", out var n) && n is string name
                        && !(o.TryGetValue("subtask", out var st) && st is bool sub && sub)) names.Add(name);   // 하위 작업은 상위 이슈가 필요해 제외
            return names;
        }

        /// <summary>이슈를 만든다(쓰기). 만든 이슈의 키를 돌려준다. priority 를 받지 않는 화면이면 priority 없이 한 번 더 시도한다.</summary>
        public string CreateIssue(string project, string issueType, string summary, string description, IList<string> labels, string priority)
        {
            try { return ReadKey(Send(HttpMethod.Post, _baseUrl + "/rest/api/3/issue", BuildIssueJson(project, issueType, summary, description, labels, priority))); }
            catch (JiraException e) when (e.StatusCode == 400 && priority != null && e.Message.Contains("priority"))
            {
                return ReadKey(Send(HttpMethod.Post, _baseUrl + "/rest/api/3/issue", BuildIssueJson(project, issueType, summary, description, labels, null)));
            }
        }

        /// <summary>이슈에 코멘트를 단다(쓰기).</summary>
        public void AddComment(string key, string text)
        {
            Send(HttpMethod.Post, _baseUrl + "/rest/api/3/issue/" + Uri.EscapeDataString(key) + "/comment", "{\"body\":" + Adf(text) + "}");
        }

        public string IssueUrl(string key) => _baseUrl + "/browse/" + key;

        internal static string BuildIssueJson(string project, string issueType, string summary, string description, IList<string> labels, string priority)
        {
            var sb = new StringBuilder();
            sb.Append("{\"fields\":{");
            sb.Append("\"project\":{\"key\":").Append(Json.Quote(project)).Append("},");
            sb.Append("\"issuetype\":{\"name\":").Append(Json.Quote(issueType)).Append("},");
            sb.Append("\"summary\":").Append(Json.Quote(summary)).Append(',');
            sb.Append("\"description\":").Append(Adf(description)).Append(',');
            sb.Append("\"labels\":[");
            for (var i = 0; i < labels.Count; i++) { if (i > 0) sb.Append(','); sb.Append(Json.Quote(labels[i])); }
            sb.Append(']');
            if (priority != null) sb.Append(",\"priority\":{\"name\":").Append(Json.Quote(priority)).Append('}');
            sb.Append("}}");
            return sb.ToString();
        }

        /// <summary>줄 단위로 문단을 만든 최소 ADF 문서. 빈 줄은 건너뛴다.</summary>
        internal static string Adf(string text)
        {
            var sb = new StringBuilder("{\"type\":\"doc\",\"version\":1,\"content\":[");
            var first = true;
            foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
            {
                if (raw.Trim().Length == 0) continue;
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":").Append(Json.Quote(raw)).Append("}]}");
            }

            if (first) sb.Append("{\"type\":\"paragraph\",\"content\":[{\"type\":\"text\",\"text\":\"-\"}]}");
            return sb.Append("]}").ToString();
        }

        private static string ReadKey(string body)
        {
            var o = JsonRead.AsObject(Json.Parse(body));
            if (o != null && o.TryGetValue("key", out var k) && k is string key) return key;
            throw new JiraException("이슈 생성 응답에 key 가 없다.");
        }

        private string Send(HttpMethod method, string url, string body)
        {
            try
            {
                using (var msg = new HttpRequestMessage(method, url))
                {
                    if (body != null) msg.Content = new StringContent(body, Encoding.UTF8, "application/json");
                    using (var resp = _http.SendAsync(msg).GetAwaiter().GetResult())
                    {
                        var text = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                        if (resp.IsSuccessStatusCode) return text;
                        throw new JiraException("Jira HTTP " + (int)resp.StatusCode + ": " + Scrub(Shorten(text)), (int)resp.StatusCode);
                    }
                }
            }
            catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException)
            {
                throw new JiraException("Jira 연결 실패: " + Scrub(e.Message));
            }
        }

        private string Scrub(string s) => string.IsNullOrEmpty(_secret) || string.IsNullOrEmpty(s) ? s : s.Replace(_secret, "***");
        private static string Shorten(string s) => s == null ? "" : (s.Length <= 400 ? s : s.Substring(0, 400) + "…");

        public void Dispose() => _http.Dispose();
    }
}
