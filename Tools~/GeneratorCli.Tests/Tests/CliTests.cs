using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Testing.Shared.Generator;
using Testing.Shared.Generator.Cli;

namespace Testing.Shared.Generator.Tests
{
    internal sealed class FakeHandler : HttpMessageHandler
    {
        public readonly List<HttpRequestMessage> Requests = new List<HttpRequestMessage>();
        public readonly List<string> Bodies = new List<string>();
        public Func<string, HttpResponseMessage> Respond;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            Requests.Add(request);
            Bodies.Add(body);
            return Task.FromResult(Respond(body));
        }

        public static HttpResponseMessage Json(string text, HttpStatusCode code = HttpStatusCode.OK)
            => new HttpResponseMessage(code) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    }

    internal static class CliFx
    {
        public const string ModelsJson = @"{
  ""fx"": { ""USD"": 1325, ""CNY"": 200 },
  ""profiles"": {
    ""haiku"": { ""kind"": ""api"", ""provider"": ""claude"", ""model"": ""claude-haiku-5-5"", ""apiKeyEnv"": ""ANTHROPIC_API_KEY"",
                 ""price"": { ""currency"": ""USD"", ""inputPerM"": 0.10, ""outputPerM"": 0.50 } },
    ""gem"":   { ""kind"": ""api"", ""provider"": ""gemini"", ""model"": ""gemini-3.1-flash-lite"", ""apiKeyEnv"": ""GEMINI_API_KEY"", ""jsonMode"": ""json"",
                 ""extraBody"": { ""generationConfig"": { ""thinkingConfig"": { ""thinkingLevel"": ""low"" } } },
                 ""price"": { ""currency"": ""USD"", ""inputPerM"": 0.25, ""outputPerM"": 1.5 } },
    ""ds"":    { ""kind"": ""api"", ""provider"": ""deepseek"", ""model"": ""deepseek-flash"", ""apiKeyEnv"": ""DEEPSEEK_API_KEY"", ""jsonMode"": ""json"",
                 ""extraBody"": { ""thinking"": { ""type"": ""disabled"" } },
                 ""price"": { ""currency"": ""CNY"", ""inputPerM"": 2, ""outputPerM"": 8 } },
    ""qwen"":  { ""kind"": ""local"", ""baseUrl"": ""http://localhost:11434/v1"", ""model"": ""qwen2.5-coder:7b"", ""jsonMode"": ""json"" }
  }
}";
        public static ModelConfig Config()
        {
            var cfg = ModelConfig.Load(ModelsJson, out var r);
            Assert.That(cfg, Is.Not.Null, r.ToFeedback());
            return cfg;
        }

        public static LlmRequest Req(string stage = "design", string id = "FR-X") => new LlmRequest { System = "시스템", User = "사용자 JSON", Stage = stage, RequirementId = id };

        public static string DataDir => Fx.Dir;
    }

    [TestFixture]
    public class ModelConfigTests
    {
        [Test]
        public void 프로필을_읽는다()
        {
            var cfg = CliFx.Config();
            Assert.That(cfg.Profiles.Count, Is.EqualTo(4));
            Assert.That(cfg.Find("qwen").Label, Is.EqualTo("local"), "로컬은 서버 종류와 상관없이 local 로만 표기");
            Assert.That(cfg.Find("qwen").Format, Is.EqualTo("chat"));
            Assert.That(cfg.Find("haiku").Format, Is.EqualTo("anthropic"));
        }

        [Test]
        public void 원화_환산()
        {
            var cfg = CliFx.Config();
            // 입력 1M, 출력 1M: haiku = (0.10 + 0.50) 달러 x 1325
            Assert.That(cfg.Krw(cfg.Find("haiku"), 1000000, 1000000), Is.EqualTo(0.6 * 1325).Within(0.001));
            // deepseek 위안 단가
            Assert.That(cfg.Krw(cfg.Find("ds"), 1000000, 0), Is.EqualTo(2 * 200).Within(0.001));
            Assert.That(cfg.Krw(cfg.Find("qwen"), 1000000, 1000000), Is.EqualTo(0));
        }

        [TestCase("{\"profiles\":{\"a\":{\"kind\":\"api\",\"provider\":\"claude\",\"model\":\"m\"}}}", "apiKeyEnv")]
        [TestCase("{\"profiles\":{\"a\":{\"kind\":\"local\",\"model\":\"m\"}}}", "baseUrl")]
        [TestCase("{\"profiles\":{\"a\":{\"kind\":\"api\",\"provider\":\"foo\",\"model\":\"m\",\"apiKeyEnv\":\"K\"}}}", "provider")]
        [TestCase("{\"profiles\":{\"a\":{\"kind\":\"api\",\"provider\":\"claude\",\"model\":\"m\",\"apiKeyEnv\":\"K\",\"price\":{\"currency\":\"EUR\",\"inputPerM\":1,\"outputPerM\":1}}}}", "fx")]
        public void 잘못된_설정은_거부한다(string json, string keyword)
        {
            var cfg = ModelConfig.Load(json, out var r);
            Assert.That(cfg, Is.Null);
            Assert.That(r.ToFeedback(), Does.Contain(keyword));
        }
    }

    [TestFixture]
    public class AdapterTests
    {
        [Test]
        public void Claude_요청과_응답()
        {
            var p = CliFx.Config().Find("haiku");
            var call = Adapters.For(p).Build(p, CliFx.Req(), "SECRET-KEY");
            Assert.That(call.Url, Is.EqualTo("https://api.anthropic.com/v1/messages"));
            Assert.That(call.Headers["x-api-key"], Is.EqualTo("SECRET-KEY"));
            Assert.That(call.Body, Does.Not.Contain("SECRET-KEY"), "키는 본문에 들어가면 안 된다");
            var body = (Dictionary<string, object>)Json.Parse(call.Body);
            Assert.That(body["model"], Is.EqualTo("claude-haiku-5-5"));
            Assert.That(body["system"], Is.EqualTo("시스템"));
            Assert.That(body.ContainsKey("temperature"), Is.False, "지정하지 않으면 보내지 않는다");

            var r = Adapters.For(p).Parse("{\"content\":[{\"type\":\"thinking\",\"thinking\":\"x\"},{\"type\":\"text\",\"text\":\"{\\\"a\\\":1}\"}],\"usage\":{\"input_tokens\":100,\"output_tokens\":20,\"cache_read_input_tokens\":50}}");
            Assert.That(r.Text, Is.EqualTo("{\"a\":1}"));
            Assert.That(r.InputTokens, Is.EqualTo(150));
            Assert.That(r.OutputTokens, Is.EqualTo(20));
        }

        [Test]
        public void Gemini_요청에는_JSON모드와_생각수준이_합쳐진다()
        {
            var p = CliFx.Config().Find("gem");
            var call = Adapters.For(p).Build(p, CliFx.Req(), "K");
            Assert.That(call.Url, Is.EqualTo("https://generativelanguage.googleapis.com/v1beta/models/gemini-3.1-flash-lite:generateContent"));
            Assert.That(call.Headers["x-goog-api-key"], Is.EqualTo("K"));
            var body = (Dictionary<string, object>)Json.Parse(call.Body);
            var gen = (Dictionary<string, object>)body["generationConfig"];
            Assert.That(gen["responseMimeType"], Is.EqualTo("application/json"));
            Assert.That(gen.ContainsKey("maxOutputTokens"), Is.True, "extraBody 가 기존 항목을 지우지 않고 합쳐져야 한다");
            Assert.That(((Dictionary<string, object>)((Dictionary<string, object>)gen["thinkingConfig"]))["thinkingLevel"], Is.EqualTo("low"));
        }

        [Test]
        public void Gemini_응답은_생각요약을_빼고_생각토큰을_출력에_더한다()
        {
            var p = CliFx.Config().Find("gem");
            var r = Adapters.For(p).Parse("{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"생각\",\"thought\":true},{\"text\":\"{}\"}]}}],\"usageMetadata\":{\"promptTokenCount\":10,\"candidatesTokenCount\":5,\"thoughtsTokenCount\":30}}");
            Assert.That(r.Text, Is.EqualTo("{}"));
            Assert.That(r.InputTokens, Is.EqualTo(10));
            Assert.That(r.OutputTokens, Is.EqualTo(35));
        }

        [Test]
        public void 채팅형식_DeepSeek과_로컬()
        {
            var cfg = CliFx.Config();
            var ds = cfg.Find("ds");
            var call = Adapters.For(ds).Build(ds, CliFx.Req(), "DK");
            Assert.That(call.Url, Is.EqualTo("https://api.deepseek.com/chat/completions"));
            Assert.That(call.Headers["Authorization"], Is.EqualTo("Bearer DK"));
            var body = (Dictionary<string, object>)Json.Parse(call.Body);
            Assert.That(((Dictionary<string, object>)body["response_format"])["type"], Is.EqualTo("json_object"));
            Assert.That(((Dictionary<string, object>)body["thinking"])["type"], Is.EqualTo("disabled"));

            var q = cfg.Find("qwen");
            var lc = Adapters.For(q).Build(q, CliFx.Req(), "");
            Assert.That(lc.Url, Is.EqualTo("http://localhost:11434/v1/chat/completions"));
            Assert.That(lc.Headers.ContainsKey("Authorization"), Is.False, "로컬은 키가 없으면 인증 헤더를 보내지 않는다");

            var r = Adapters.For(ds).Parse("{\"choices\":[{\"message\":{\"content\":\"{}\",\"reasoning_content\":\"...\"}}],\"usage\":{\"prompt_tokens\":7,\"completion_tokens\":9}}");
            Assert.That(r.Text, Is.EqualTo("{}"));
            Assert.That(r.InputTokens, Is.EqualTo(7));
            Assert.That(r.OutputTokens, Is.EqualTo(9));
        }

        [Test]
        public void API_오류_본문은_예외()
        {
            var p = CliFx.Config().Find("haiku");
            Assert.Throws<LlmCallException>(() => Adapters.For(p).Parse("{\"error\":{\"message\":\"bad\"}}"));
            Assert.Throws<LlmCallException>(() => Adapters.For(p).Parse("html"));
        }
    }

    [TestFixture]
    public class HttpClientTests
    {
        static HttpLlmClient Make(string profile, FakeHandler h, RunLedger ledger, List<TimeSpan> sleeps, string key = "SECRET-KEY", string rawDir = null)
        {
            var cfg = CliFx.Config();
            return new HttpLlmClient(cfg.Find(profile), cfg, key, h, ledger, rawDir, t => sleeps.Add(t));
        }

        const string Ok = "{\"content\":[{\"type\":\"text\",\"text\":\"{}\"}],\"usage\":{\"input_tokens\":1000,\"output_tokens\":500}}";

        [Test]
        public void 사용량으로_원화_비용을_센다()
        {
            var h = new FakeHandler { Respond = _ => FakeHandler.Json(Ok) };
            var ledger = new RunLedger();
            using (var c = Make("haiku", h, ledger, new List<TimeSpan>()))
                c.Complete(CliFx.Req());
            // (1000 x 0.10 + 500 x 0.50) / 1e6 달러 x 1325원
            Assert.That(ledger.SpentKrw, Is.EqualTo((1000 * 0.10 + 500 * 0.50) / 1e6 * 1325).Within(1e-9));
            Assert.That(ledger.Records[0].TokensEstimated, Is.False);
        }

        [Test]
        public void 일시_오류는_기다렸다_다시_보낸다()
        {
            var n = 0;
            var h = new FakeHandler { Respond = _ => ++n < 3 ? FakeHandler.Json("{}", HttpStatusCode.TooManyRequests) : FakeHandler.Json(Ok) };
            var sleeps = new List<TimeSpan>();
            var ledger = new RunLedger();
            using (var c = Make("haiku", h, ledger, sleeps)) c.Complete(CliFx.Req());
            Assert.That(h.Requests.Count, Is.EqualTo(3));
            Assert.That(sleeps.Count, Is.EqualTo(2));
            Assert.That(sleeps[1], Is.GreaterThan(sleeps[0]), "기다리는 시간이 늘어난다");
            Assert.That(ledger.Records[0].NetworkRetries, Is.EqualTo(2));
        }

        [Test]
        public void 영구_오류는_다시_보내지_않고_키는_메시지에_안_나온다()
        {
            var h = new FakeHandler { Respond = _ => FakeHandler.Json("{\"error\":\"invalid key SECRET-KEY\"}", HttpStatusCode.Unauthorized) };
            var sleeps = new List<TimeSpan>();
            using (var c = Make("haiku", h, new RunLedger(), sleeps))
            {
                var e = Assert.Throws<LlmCallException>(() => c.Complete(CliFx.Req()));
                Assert.That(e.Message, Does.Contain("401"));
                Assert.That(e.Message, Does.Not.Contain("SECRET-KEY"));
            }
            Assert.That(h.Requests.Count, Is.EqualTo(1));
            Assert.That(sleeps, Is.Empty);
        }

        [Test]
        public void 끝까지_일시_오류면_예외()
        {
            var h = new FakeHandler { Respond = _ => FakeHandler.Json("{}", HttpStatusCode.ServiceUnavailable) };
            using (var c = Make("haiku", h, new RunLedger(), new List<TimeSpan>()))
                Assert.Throws<LlmCallException>(() => c.Complete(CliFx.Req()));
            Assert.That(h.Requests.Count, Is.EqualTo(4), "첫 시도 + 재시도 3회");
        }

        [Test]
        public void 예산을_넘기면_호출_전에_멈춘다()
        {
            var h = new FakeHandler { Respond = _ => FakeHandler.Json(Ok) };
            var ledger = new RunLedger { BudgetKrw = 0.0001 };
            using (var c = Make("haiku", h, ledger, new List<TimeSpan>()))
                Assert.Throws<BudgetExceededException>(() => c.Complete(CliFx.Req()));
            Assert.That(h.Requests.Count, Is.EqualTo(0), "돈이 나가는 호출은 하지 않는다");
        }

        [Test]
        public void 서버가_사용량을_안주면_추정으로_표시한다()
        {
            var h = new FakeHandler { Respond = _ => FakeHandler.Json("{\"choices\":[{\"message\":{\"content\":\"{\\\"a\\\":1}\"}}]}") };
            var ledger = new RunLedger();
            using (var c = Make("qwen", h, ledger, new List<TimeSpan>(), key: ""))
                c.Complete(CliFx.Req());
            Assert.That(ledger.Records[0].TokensEstimated, Is.True);
            Assert.That(ledger.Records[0].InputTokens, Is.GreaterThan(0));
            Assert.That(ledger.Records[0].Krw, Is.EqualTo(0), "로컬은 비용 0");
        }

        [Test]
        public void 저장물에는_키가_없다()
        {
            var dir = Path.Combine(Path.GetTempPath(), "gcli_raw_" + Guid.NewGuid().ToString("N"));
            var h = new FakeHandler { Respond = _ => FakeHandler.Json(Ok) };
            using (var c = Make("haiku", h, new RunLedger(), new List<TimeSpan>(), rawDir: dir)) c.Complete(CliFx.Req());
            var files = Directory.GetFiles(dir);
            Assert.That(files.Length, Is.EqualTo(2));
            foreach (var f in files) Assert.That(File.ReadAllText(f), Does.Not.Contain("SECRET-KEY"));
            Directory.Delete(dir, true);
        }
    }

    [TestFixture]
    public class CommandTests
    {
        static CommandEnvironment Env(FakeHandler h, Dictionary<string, string> vars, StringWriter w)
            => new CommandEnvironment { GetEnv = k => vars.TryGetValue(k, out var v) ? v : null, HandlerFactory = () => h, Sleep = _ => { }, Out = w };

        [Test]
        public void doctor_키가_없으면_호출하지_않고_실패()
        {
            var h = new FakeHandler { Respond = _ => FakeHandler.Json("{}") };
            var w = new StringWriter();
            var rc = Commands.Doctor(CliFx.Config(), new[] { "haiku" }, Env(h, new Dictionary<string, string>(), w));
            Assert.That(rc, Is.EqualTo(1));
            Assert.That(w.ToString(), Does.Contain("ANTHROPIC_API_KEY"));
            Assert.That(h.Requests.Count, Is.EqualTo(0));
        }

        [Test]
        public void doctor_정상이면_사용량과_원화를_보이고_키는_안_보인다()
        {
            var h = new FakeHandler
            {
                Respond = _ => FakeHandler.Json("{\"content\":[{\"type\":\"text\",\"text\":\"{\\\"status\\\":\\\"ok\\\"}\"}],\"usage\":{\"input_tokens\":30,\"output_tokens\":8}}"),
            };
            var w = new StringWriter();
            var rc = Commands.Doctor(CliFx.Config(), new[] { "haiku" }, Env(h, new Dictionary<string, string> { { "ANTHROPIC_API_KEY", "SECRET-KEY" } }, w));
            Assert.That(rc, Is.EqualTo(0), w.ToString());
            Assert.That(w.ToString(), Does.Contain("입력 30, 출력 8"));
            Assert.That(w.ToString(), Does.Contain("원"));
            Assert.That(w.ToString(), Does.Not.Contain("SECRET-KEY"));
        }

        [Test]
        public void doctor_로컬은_키_없이_주소로_확인한다()
        {
            var h = new FakeHandler { Respond = _ => FakeHandler.Json("{\"choices\":[{\"message\":{\"content\":\"{\\\"status\\\":\\\"ok\\\"}\"}}],\"usage\":{\"prompt_tokens\":20,\"completion_tokens\":5}}") };
            var w = new StringWriter();
            var rc = Commands.Doctor(CliFx.Config(), new[] { "qwen" }, Env(h, new Dictionary<string, string>(), w));
            Assert.That(rc, Is.EqualTo(0), w.ToString());
            Assert.That(w.ToString(), Does.Contain("localhost:11434"));
            Assert.That(w.ToString(), Does.Not.Contain("ollama").IgnoreCase);
        }

        [Test]
        public void 입력파일에서_파일럿_대상을_만든다()
        {
            var inputs = GenerationInputs.Load(CliFx.DataDir);
            var items = inputs.Items(new[] { "FR-FRESH-001", "FR-DROP-017", "FR-INT-007", "FR-FRESH-005" });
            Assert.That(items[0].TargetClasses, Does.Contain("IngredientItem").And.Contain("IngredientDefinition"));
            Assert.That(items[1].TargetClasses, Is.EquivalentTo(new[] { "ThrownItem" }));
            Assert.That(items[2].TargetClasses, Does.Contain("PlayerInteraction").And.Contain("PlayerHands"));
            Assert.That(items[3].DesignOnly, Is.True, "C 분류는 TC 설계만");
        }

        [Test]
        public void estimate_API는_양수_로컬은_0()
        {
            var inputs = GenerationInputs.Load(CliFx.DataDir);
            var list = Commands.EstimateCosts(CliFx.Config(), new[] { "haiku", "ds", "qwen" }, inputs, new[] { "FR-FRESH-001", "FR-DROP-017" }, 1.0);
            Assert.That(list.Single(e => e.Profile == "haiku").Krw, Is.GreaterThan(0));
            Assert.That(list.Single(e => e.Profile == "qwen").Krw, Is.EqualTo(0));
            Assert.That(list[0].InputTokens, Is.GreaterThan(2000));
        }

        /// <summary>가짜 서버가 요구사항별 모의 응답을 돌려주면 generate 가 파일을 쓴다(DeepSeek 형식).</summary>
        [Test]
        public void generate_전_구간()
        {
            var ids = new[] { "FR-FRESH-001", "FR-DROP-017", "FR-FRESH-005" };
            var h = new FakeHandler();
            h.Respond = body =>
            {
                var user = (string)((Dictionary<string, object>)((List<object>)((Dictionary<string, object>)Json.Parse(body))["messages"])[1]).ToDictionary(kv => kv.Key, kv => kv.Value)["content"];
                var m = Regex.Match(user, @"(FR-[A-Z]+-\d+) 의 (TC 설계|실행 계획)[를을]? JSON");
                Assert.That(m.Success, Is.True, "요청 문구에서 요구사항을 찾지 못함");
                var mock = Fx.Mock(m.Groups[1].Value + (m.Groups[2].Value == "TC 설계" ? ".design" : ".plan"));
                var wrapped = "{\"choices\":[{\"message\":{\"content\":" + Json.Quote(mock) + "}}],\"usage\":{\"prompt_tokens\":2000,\"completion_tokens\":400}}";
                return FakeHandler.Json(wrapped);
            };

            var outDir = Path.Combine(Path.GetTempPath(), "gcli_gen_" + Guid.NewGuid().ToString("N"));
            var w = new StringWriter();
            var inputs = GenerationInputs.Load(CliFx.DataDir);
            var rc = Commands.Generate(CliFx.Config(), inputs,
                new GenerateOptions { ProfileName = "ds", Ids = ids.ToList(), OutDir = outDir }, Env(h, new Dictionary<string, string> { { "DEEPSEEK_API_KEY", "DK" } }, w));

            Assert.That(rc, Is.EqualTo(0), w.ToString());
            var d = Path.Combine(outDir, "ds");
            Assert.That(File.Exists(Path.Combine(d, "FR-FRESH-001.design.json")), Is.True);
            Assert.That(File.Exists(Path.Combine(d, "FR-DROP-017.plan.json")), Is.True);
            Assert.That(File.Exists(Path.Combine(d, "FR-FRESH-005.plan.json")), Is.False, "C 분류는 2단계 없음");
            var cs = File.ReadAllText(Path.Combine(d, "GeneratedTests_ds.cs"));
            Assert.That(cs, Does.Contain("GEN-FR-DROP-017-01"));
            Assert.That(Fx.SyntaxErrors(cs), Is.Empty);
            var summary = File.ReadAllText(Path.Combine(d, "summary.md"));
            Assert.That(summary, Does.Contain("호출 5회"));      // 1단계 3 + 2단계 2
            Assert.That(summary, Does.Contain("원"));
            Assert.That(File.ReadAllText(Path.Combine(d, "calls.jsonl")), Does.Not.Contain("DK"));
            Directory.Delete(outDir, true);
        }

        [Test]
        public void 쌍둥이는_첫_확인_앞의_행동만_뺀다()
        {
            var pc = new PlanCase { Name = "T", Steps = new List<PlanStep> {
                new PlanStep { Op = "create", As = "a", Type = "X" },
                new PlanStep { Op = "call", Target = "a", Method = "Init" },
                new PlanStep { Op = "assume", ActualTarget = "a", ActualMember = "Ready", Is = "true" },
                new PlanStep { Op = "call", Target = "a", Method = "Hold" },
                new PlanStep { Op = "measureDt", As = "dt" },
                new PlanStep { Op = "invokePrivate", Target = "a", Method = "Update" },
                new PlanStep { Op = "expect", ActualTarget = "a", ActualMember = "Life", Is = "equal" } } };
            var t = PlanTwin.WithoutAction(pc);
            Assert.That(t.Name, Is.EqualTo("T_NoAct"));
            Assert.That(t.Steps.Select(s => s.Op + (s.Method ?? "")).ToList(), Is.EqualTo(new[] { "create", "callInit", "assume", "callHold", "measureDt", "expect" }), "바로 앞 행동(Update)만 뺀다");

            var noAct = new PlanCase { Name = "U", Steps = new List<PlanStep> { new PlanStep { Op = "create", As = "a" }, new PlanStep { Op = "expect", ActualTarget = "a" } } };
            Assert.That(PlanTwin.WithoutAction(noAct), Is.Null);

            var usesResult = new PlanCase { Name = "V", Steps = new List<PlanStep> {
                new PlanStep { Op = "create", As = "a" },
                new PlanStep { Op = "call", Target = "a", Method = "Get", As = "r" },
                new PlanStep { Op = "expect", ActualTarget = "r", ActualMember = "X" } } };
            Assert.That(PlanTwin.WithoutAction(usesResult), Is.Null);
        }

        /// <summary>주 모델이 2단계를 못 넘긴 요구사항만 대체 모델이 처음부터 다시 만든다.</summary>
        [Test]
        public void generate_대체_모델은_계획이_없는_요구사항만_다시_처리()
        {
            var ids = new[] { "FR-FRESH-001", "FR-DROP-017" };
            var h = new FakeHandler();
            var models = new List<string>();
            h.Respond = body =>
            {
                var root = (Dictionary<string, object>)Json.Parse(body);
                var model = (string)root["model"];
                var user = (string)((Dictionary<string, object>)((List<object>)root["messages"])[1])["content"];
                var m = Regex.Match(user, @"(FR-[A-Z]+-\d+) 의 (TC 설계|실행 계획)[를을]? JSON");
                Assert.That(m.Success, Is.True, "요청 문구에서 요구사항을 찾지 못함");
                var id = m.Groups[1].Value;
                var plan = m.Groups[2].Value != "TC 설계";
                models.Add(model + " " + id + (plan ? " plan" : " design"));
                var mock = Fx.Mock(id + (plan ? ".plan" : ".design"));
                if (model == "qwen2.5-coder:7b" && plan && id == "FR-DROP-017") mock = "{}";     // 주 모델은 DROP-017 계획을 끝내 못 만듦
                return FakeHandler.Json("{\"choices\":[{\"message\":{\"content\":" + Json.Quote(mock) + "}}],\"usage\":{\"prompt_tokens\":100,\"completion_tokens\":40}}");
            };
            var outDir = Path.Combine(Path.GetTempPath(), "gcli_fb_" + Guid.NewGuid().ToString("N"));
            var w = new StringWriter();
            var inputs = GenerationInputs.Load(CliFx.DataDir);
            var rc = Commands.Generate(CliFx.Config(), inputs,
                new GenerateOptions { ProfileName = "qwen", Ids = ids.ToList(), OutDir = outDir, FallbackProfile = "ds" },
                Env(h, new Dictionary<string, string> { { "DEEPSEEK_API_KEY", "DK" } }, w));
            Assert.That(rc, Is.EqualTo(0), w.ToString());
            var d = Path.Combine(outDir, "qwen");
            Assert.That(models.Where(x => x.StartsWith("deepseek-flash")).ToList(), Is.EqualTo(new[] { "deepseek-flash FR-DROP-017 design", "deepseek-flash FR-DROP-017 plan" }));
            Assert.That(File.Exists(Path.Combine(d, "FR-DROP-017.plan.json")), Is.True);
            var cs = File.ReadAllText(Path.Combine(d, "GeneratedTests_qwen.cs"));
            Assert.That(cs, Does.Contain("GEN-FR-DROP-017-01"));
            Assert.That(cs, Does.Contain("GEN-FR-FRESH-001-01"));
            Assert.That(File.ReadAllText(Path.Combine(d, "summary.md")), Does.Contain("대체 모델 ds: 바꿈 FR-DROP-017"));
            Directory.Delete(outDir, true);
        }

        [Test]
        public void generate_예산이_끊겨도_앞의_결과는_남긴다()
        {
            var h = new FakeHandler();
            h.Respond = body =>
            {
                var mock = Fx.Mock("FR-FRESH-001.design");
                return FakeHandler.Json("{\"choices\":[{\"message\":{\"content\":" + Json.Quote(mock) + "}}],\"usage\":{\"prompt_tokens\":1000000,\"completion_tokens\":0}}");
            };
            var outDir = Path.Combine(Path.GetTempPath(), "gcli_bud_" + Guid.NewGuid().ToString("N"));
            var w = new StringWriter();
            var inputs = GenerationInputs.Load(CliFx.DataDir);
            // 첫 호출이 입력 1M 토큰(= 400원)으로 계산되어 예산 300원을 넘긴 뒤 다음 호출 전에 멈춘다
            var rc = Commands.Generate(CliFx.Config(), inputs,
                new GenerateOptions { ProfileName = "ds", Ids = new List<string> { "FR-FRESH-005", "FR-FRESH-001" }, OutDir = outDir, BudgetKrw = 300 },
                Env(h, new Dictionary<string, string> { { "DEEPSEEK_API_KEY", "DK" } }, w));
            Assert.That(rc, Is.EqualTo(3));
            Assert.That(w.ToString(), Does.Contain("중단됨"));
            Assert.That(h.Requests.Count, Is.EqualTo(1));
            Directory.Delete(outDir, true);
        }

        const string UnpricedJson = @"{ ""fx"": { ""USD"": 1325 }, ""profiles"": {
            ""np"": { ""kind"": ""api"", ""provider"": ""deepseek"", ""model"": ""deepseek-x"", ""apiKeyEnv"": ""DEEPSEEK_API_KEY"", ""jsonMode"": ""json"" } } }";

        [Test]
        public void generate_단가_없는_API_모델은_기본_거부_허용하면_진행()
        {
            var cfg = ModelConfig.Load(UnpricedJson, out var r);
            Assert.That(cfg, Is.Not.Null, r.ToFeedback());
            var inputs = GenerationInputs.Load(CliFx.DataDir);
            var vars = new Dictionary<string, string> { { "DEEPSEEK_API_KEY", "DK" } };

            var h = new FakeHandler { Respond = _ => FakeHandler.Json("{}") };
            var w = new StringWriter();
            var outDir = Path.Combine(Path.GetTempPath(), "gcli_np_" + Guid.NewGuid().ToString("N"));
            var rc = Commands.Generate(cfg, inputs, new GenerateOptions { ProfileName = "np", Ids = new List<string> { "FR-FRESH-005" }, OutDir = outDir }, Env(h, vars, w));
            Assert.That(rc, Is.EqualTo(2));
            Assert.That(w.ToString(), Does.Contain("단가가 등록되지 않은"));
            Assert.That(h.Requests.Count, Is.EqualTo(0), "거부했으면 호출이 없어야 한다");

            var h2 = new FakeHandler { Respond = _ => FakeHandler.Json("{\"choices\":[{\"message\":{\"content\":\"{}\"}}],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":5}}") };
            Commands.Generate(cfg, inputs, new GenerateOptions { ProfileName = "np", Ids = new List<string> { "FR-FRESH-005" }, OutDir = outDir, AllowUnpriced = true }, Env(h2, vars, new StringWriter()));
            Assert.That(h2.Requests.Count, Is.GreaterThan(0), "허용하면 호출한다");
            if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
        }

        [Test]
        public void API_키_앞뒤_공백과_줄바꿈은_잘라서_보낸다()
        {
            var h = new FakeHandler { Respond = _ => FakeHandler.Json("{\"choices\":[{\"message\":{\"content\":\"{}\"}}],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":5}}") };
            var outDir = Path.Combine(Path.GetTempPath(), "gcli_key_" + Guid.NewGuid().ToString("N"));
            var inputs = GenerationInputs.Load(CliFx.DataDir);
            Commands.Generate(CliFx.Config(), inputs, new GenerateOptions { ProfileName = "ds", Ids = new List<string> { "FR-FRESH-005" }, OutDir = outDir },
                Env(h, new Dictionary<string, string> { { "DEEPSEEK_API_KEY", "  DK-KEY \n" } }, new StringWriter()));
            Assert.That(h.Requests.Count, Is.GreaterThan(0));
            Assert.That(h.Requests[0].Headers.Authorization.Parameter, Is.EqualTo("DK-KEY"));
            if (Directory.Exists(outDir)) Directory.Delete(outDir, true);
        }
    }
}
