using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Testing.Shared.Generator.Cli;

namespace Testing.Shared.Triage.Cli
{
    /// <summary>HttpLlmClient 를 ITriageModel 로 감싼다. 호출 실패와 예산 초과는 첫 사유만 남기고 빈 응답으로 돌려, 나머지 건의 기록이 끊기지 않게 한다.</summary>
    internal sealed class ClientModel : ITriageModel
    {
        private readonly Testing.Shared.Generator.ILlmClient _client;
        public string Stopped;
        public int Calls;

        public ClientModel(Testing.Shared.Generator.ILlmClient client) { _client = client; }

        public string Complete(string system, string user)
        {
            if (Stopped != null) return "";
            Calls++;
            try
            {
                var r = _client.Complete(new Testing.Shared.Generator.LlmRequest { System = system, User = user, Stage = "triage", RequirementId = "triage", Attempt = 0 });
                return r.Text ?? "";
            }
            catch (BudgetExceededException e) { Stopped = e.Message; return ""; }
            catch (LlmCallException e) { Stopped = "모델 호출 실패: " + e.Message; return ""; }
        }
    }

    public static class Program
    {
        private const string Usage = @"사용법
  Testing.Shared.Triage.Cli --xml <결과.xml> --models <models.json> --profile <프로필> --project <Jira 프로젝트 키> --jira-url <주소> [옵션]

옵션
  --out <폴더>          결과 저장 위치(기본 triage-out)
  --known <파일>        알려진 결함 목록(줄마다 'TC | 사유 | 티켓')
  --budget-krw <원>     예산 상한(기본 제한 없음)
  --limit <건수>        분류할 실패 건수 상한(기본 20)
  --run-url <주소>      이슈 설명에 남길 실행 주소
  --create true         승인된 분류를 Jira 에 반영(없으면 조회와 분류만 함)

환경 변수: JIRA_EMAIL, JIRA_API_TOKEN(둘 다 없으면 Jira 조회 없이 분류만), 프로필의 apiKeyEnv.
키와 토큰은 파일, 로그, 출력에 쓰지 않음.";

        public static int Main(string[] args)
        {
            try { return Run(args); }
            catch (Exception e) when (e is ArgumentException || e is FileNotFoundException || e is DirectoryNotFoundException || e is FormatException || e is TriageInputException)
            {
                Console.WriteLine("오류: " + e.Message);
                return 2;
            }
        }

        private static int Run(string[] args)
        {
            if (args.Length == 0 || args[0] == "--help" || args[0] == "-h") { Console.WriteLine(Usage); return 2; }
            var o = ParseOptions(args);

            var xmlPath = Require(o, "xml");
            var cfg = ModelConfig.Load(File.ReadAllText(Require(o, "models"), Encoding.UTF8), out var vr);
            if (cfg == null) { Console.WriteLine("models.json 오류\n" + vr.ToFeedback()); return 2; }

            var profileName = Require(o, "profile");
            var p = cfg.Find(profileName);
            if (p == null) { Console.WriteLine("프로필 없음: " + profileName); return 2; }
            if (!p.IsLocal && !p.PriceKnown && !o.ContainsKey("allow-unpriced"))
            {
                Console.WriteLine("단가가 등록되지 않은 모델: " + p.Model + "\n예산 상한이 적용되지 않음. models.json 에 price 를 채우거나 --allow-unpriced true 지정");
                return 2;
            }

            var apiKey = "";
            if (!p.IsLocal)
            {
                apiKey = (Environment.GetEnvironmentVariable(p.ApiKeyEnv) ?? "").Trim();
                if (string.IsNullOrEmpty(apiKey)) { Console.WriteLine("환경 변수 " + p.ApiKeyEnv + " 비어 있음"); return 2; }
            }

            var create = o.TryGetValue("create", out var cv) && cv == "true";
            var project = Require(o, "project");
            var email = (Environment.GetEnvironmentVariable("JIRA_EMAIL") ?? "").Trim();
            var token = (Environment.GetEnvironmentVariable("JIRA_API_TOKEN") ?? "").Trim();
            var hasJira = email.Length > 0 && token.Length > 0;
            if (create && !hasJira) { Console.WriteLine("Jira 에 반영하려면 JIRA_EMAIL 과 JIRA_API_TOKEN 이 필요함"); return 2; }

            var options = new PipelineOptions
            {
                Project = project,
                Create = create,
                ModelName = p.Model,
                RunUrl = o.TryGetValue("run-url", out var ru) ? ru : "",
                KnownDefectKeys = o.TryGetValue("known", out var kp) ? ReadKnown(kp) : new List<string>(),
            };
            if (o.TryGetValue("limit", out var lim)) options.Limit = int.Parse(lim, CultureInfo.InvariantCulture);

            var ledger = new RunLedger();
            if (o.TryGetValue("budget-krw", out var b)) ledger.BudgetKrw = double.Parse(b, CultureInfo.InvariantCulture);

            var outDir = o.TryGetValue("out", out var od) ? od : "triage-out";
            Directory.CreateDirectory(outDir);

            var xml = File.ReadAllText(xmlPath, Encoding.UTF8);
            PipelineResult result;
            ClientModel model;
            JiraClient jira = null;
            try
            {
                if (hasJira) jira = new JiraClient(Require(o, "jira-url"), email, token);
                using (var client = new HttpLlmClient(p, cfg, apiKey, null, ledger, Path.Combine(outDir, "raw"), null))
                {
                    model = new ClientModel(client);
                    result = TriagePipeline.Run(xml, options, jira, model);
                }
            }
            finally { if (jira != null) jira.Dispose(); }

            if (model.Stopped != null) result.Notes.Add("모델 호출을 중단함: " + model.Stopped);

            var report = ReviewReport.Render(result.Items, result.Extraction) + RenderActions(result, ledger, p, create, hasJira);
            File.WriteAllText(Path.Combine(outDir, "review.md"), report, new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(outDir, "classification.json"), ClassificationJson(result), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(outDir, "jira.json"), ActionsJson(result), new UTF8Encoding(false));

            Console.WriteLine("실패 " + result.Extraction.Failures.Count + "건 중 " + result.Items.Count + "건 처리, 분류 "
                + result.Items.Count(i => i.Result != null) + "건, 모델 호출 " + model.Calls + "회, 비용 " + Won(ledger.SpentKrw));
            foreach (var a in result.Actions) Console.WriteLine("  " + a.Type + " " + a.TestName + (a.Key.Length > 0 ? " → " + a.Key + " " + a.Url : "") + (a.Note.Length > 0 ? " (" + a.Note + ")" : ""));
            foreach (var n in result.Notes) Console.WriteLine("  참고: " + n);
            Console.WriteLine("저장: " + Path.GetFullPath(outDir));
            return model.Stopped == null ? 0 : 3;
        }

        private static string Won(double krw) => "₩" + krw.ToString("N0", CultureInfo.InvariantCulture);

        private static string RenderActions(PipelineResult r, RunLedger ledger, ModelProfile p, bool create, bool hasJira)
        {
            var sb = new StringBuilder();
            sb.Append("\n## Jira 반영\n\n");
            sb.Append("| 항목 | 값 |\n|---|---|\n");
            sb.Append("| 모드 | " + (create ? "생성 켬" : "생성 끔(조회와 분류만)") + " |\n");
            sb.Append("| Jira 접속 | " + (hasJira ? "있음" : "없음") + " |\n");
            sb.Append("| 모델 | " + p.Model + " |\n");
            sb.Append("| 모델 호출 | " + ledger.Records.Count + "회 |\n");
            sb.Append("| 비용 | " + Won(ledger.SpentKrw) + " |\n\n");
            if (r.Actions.Count == 0) sb.Append("반영한 항목 없음.\n");
            else
            {
                sb.Append("| 조치 | 시험 | 이슈 | 비고 |\n|---|---|---|---|\n");
                foreach (var a in r.Actions)
                    sb.Append("| " + a.Type + " | " + Cell(a.TestName) + " | " + (a.Key.Length > 0 ? "[" + a.Key + "](" + a.Url + ")" : "") + " | " + Cell(a.Note) + " |\n");
            }
            foreach (var n in r.Notes) sb.Append("\n- " + n);
            return sb.ToString() + "\n";
        }

        private static string Cell(string s) => (s ?? "").Replace("|", "\\|").Replace("\n", " ");

        private static string ClassificationJson(PipelineResult r)
        {
            var sb = new StringBuilder("[");
            var first = true;
            foreach (var item in r.Items)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append("\n  {\"testName\": " + Json.Quote(item.Failure.FullName) + ", \"classified\": " + (item.Result != null ? "true" : "false"));
                if (item.Result == null) sb.Append(", \"reason\": " + Json.Quote(item.UnclassifiedReason ?? ""));
                else sb.Append(", \"result\": " + ResultJson(item.Result));
                sb.Append('}');
            }
            return sb.Append("\n]\n").ToString();
        }

        private static string StrList(IList<string> l) => "[" + string.Join(", ", l.Select(x => Json.Quote(x ?? ""))) + "]";

        private static string ResultJson(TriageResult t)
        {
            var sb = new StringBuilder("{");
            sb.Append("\"requirementIds\": " + StrList(t.RequirementIds) + ", \"category\": " + Json.Quote(t.Category) + ", \"confidence\": " + Json.Quote(t.Confidence));
            sb.Append(", \"summary\": " + Json.Quote(t.Summary ?? "") + ", \"evidence\": " + StrList(t.Evidence) + ", \"suspectedCause\": " + Json.Quote(t.SuspectedCause ?? ""));
            sb.Append(", \"duplicateOf\": " + StrList(t.DuplicateOf) + ", \"action\": " + Json.Quote(t.Action) + ", \"needsHumanReview\": " + (t.NeedsHumanReview ? "true" : "false"));
            if (t.IssueDraft != null)
                sb.Append(", \"issueDraft\": {\"issueType\": " + Json.Quote(t.IssueDraft.IssueType ?? "") + ", \"priority\": " + Json.Quote(t.IssueDraft.Priority ?? "")
                    + ", \"labels\": " + StrList(t.IssueDraft.Labels) + ", \"description\": " + Json.Quote(t.IssueDraft.Description ?? "") + "}");
            return sb.Append('}').ToString();
        }

        private static string ActionsJson(PipelineResult r)
        {
            var sb = new StringBuilder("[");
            for (var i = 0; i < r.Actions.Count; i++)
            {
                var a = r.Actions[i];
                if (i > 0) sb.Append(',');
                sb.Append("\n  {\"type\": " + Json.Quote(a.Type) + ", \"testName\": " + Json.Quote(a.TestName) + ", \"key\": " + Json.Quote(a.Key)
                    + ", \"url\": " + Json.Quote(a.Url) + ", \"note\": " + Json.Quote(a.Note) + "}");
            }
            return sb.Append("\n]\n").ToString();
        }

        private static List<string> ReadKnown(string path)
        {
            var keys = new List<string>();
            foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var tc = line.Split('|')[0].Trim();
                if (tc.Length > 0) keys.Add(tc);
            }
            return keys;
        }

        private static string Require(Dictionary<string, string> o, string key)
        {
            if (!o.TryGetValue(key, out var v)) throw new ArgumentException("--" + key + " 가 필요하다");
            return v;
        }

        private static Dictionary<string, string> ParseOptions(string[] a)
        {
            var d = new Dictionary<string, string>();
            for (var i = 0; i < a.Length; i++)
            {
                if (!a[i].StartsWith("--")) throw new ArgumentException("알 수 없는 인자: " + a[i]);
                if (i + 1 >= a.Length) throw new ArgumentException(a[i] + " 의 값이 없다");
                d[a[i].Substring(2)] = a[++i];
            }
            return d;
        }
    }
}
