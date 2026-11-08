using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;

namespace Testing.Shared.Generator.Cli
{
    public sealed class CommandEnvironment
    {
        public Func<string, string> GetEnv = Environment.GetEnvironmentVariable;
        public Func<HttpMessageHandler> HandlerFactory = () => null;     // 시험에서 가짜 서버를 끼운다
        public Action<TimeSpan> Sleep;
        public TextWriter Out = Console.Out;
    }

    public sealed class GenerateOptions
    {
        public string ProfileName;
        public List<string> Ids = new List<string>();
        public CallGranularity Granularity = CallGranularity.Requirement;
        public string OutDir = "out";
        public double BudgetKrw = double.MaxValue;
        public int MaxRetries = 2;
        public bool AllowUnpriced;          // 단가를 모르는 API 모델은 예산 상한이 듣지 않으므로 기본은 거부
    }

    public static class Commands
    {
        public const double Stage1OutputTokens = 800;     // 가정치: 실제 호출 전의 추정에만 쓴다
        public const double Stage2OutputTokens = 1200;
        public const double RetryFactor = 1.3;

        // ---------------------------------------------------------------- doctor

        /// <summary>프로필마다 키, 주소, 모델을 확인하고 최소 호출 1번을 보낸다. 키 값은 출력하지 않는다.</summary>
        public static int Doctor(ModelConfig cfg, IEnumerable<string> names, CommandEnvironment env)
        {
            var failures = 0;
            foreach (var name in names)
            {
                var p = cfg.Find(name);
                if (p == null) { env.Out.WriteLine("[실패] " + name + ": models.json 에 없는 프로필"); failures++; continue; }

                env.Out.WriteLine("== " + p.Name + " (" + p.Label + ", " + p.Model + ")");
                string key = "";
                if (!p.IsLocal)
                {
                    key = env.GetEnv(p.ApiKeyEnv);
                    if (string.IsNullOrEmpty(key))
                    {
                        env.Out.WriteLine("  [실패] 환경 변수 " + p.ApiKeyEnv + " 가 비어 있다");
                        failures++;
                        continue;
                    }
                    env.Out.WriteLine("  키: " + p.ApiKeyEnv + " 설정됨");
                }
                else
                {
                    env.Out.WriteLine("  주소: " + p.BaseUrl);
                }

                var ledger = new RunLedger();
                using (var client = new HttpLlmClient(p, cfg, key, env.HandlerFactory(), ledger, null, env.Sleep))
                {
                    try
                    {
                        var r = client.Complete(new LlmRequest
                        {
                            System = "You are a connectivity check. Reply with a single JSON object and nothing else.",
                            User = "Reply with exactly this JSON object: {\"status\":\"ok\"}",
                            Stage = "doctor", RequirementId = "doctor", Attempt = 0,
                        });

                        var json = Json.ExtractObject(r.Text);
                        var ok = json != null && json.Replace(" ", "").Contains("\"status\":\"ok\"");
                        var rec = ledger.Records[0];
                        env.Out.WriteLine("  응답: " + (ok ? "정상" : "JSON 형식이 아님: " + Shorten(r.Text)));
                        env.Out.WriteLine("  사용량: 입력 " + rec.InputTokens + ", 출력 " + rec.OutputTokens + (rec.TokensEstimated ? " (서버가 알려주지 않아 추정)" : "")
                            + ", " + rec.Millis + "ms, " + Won(rec.Krw) + (p.PriceKnown ? "" : " (단가 미설정)"));
                        if (!ok) failures++;
                    }
                    catch (Exception e) when (e is LlmCallException || e is BudgetExceededException)
                    {
                        env.Out.WriteLine("  [실패] " + e.Message);
                        failures++;
                    }
                }
            }
            return failures == 0 ? 0 : 1;
        }

        // ---------------------------------------------------------------- estimate

        public sealed class Estimate
        {
            public string Profile;
            public long InputTokens;
            public long OutputTokens;
            public double Krw;
            public bool PriceKnown;
        }

        /// <summary>호출하지 않고 예상 비용을 계산한다. 출력 토큰은 가정치(1단계 800, 2단계 1200)와 재시도 1.3배를 쓴다.</summary>
        public static List<Estimate> EstimateCosts(ModelConfig cfg, IEnumerable<string> names, GenerationInputs inputs, IList<string> ids, double thinkFactor)
        {
            var items = inputs.Items(ids);
            long in1 = 0, in2 = 0; int n1 = 0, n2 = 0;
            const string stubDesign = "{\"requirementId\":\"X\",\"testCases\":[{\"title\":\"가\",\"technique\":\"명세 기반\",\"priority\":\"High\",\"precondition\":\"가\",\"steps\":[\"가\",\"나\"],\"testData\":\"가\",\"expected\":\"가나다라마바사\",\"evidence\":{\"quote\":\"가나다\"}}]}";

            foreach (var item in items)
            {
                var p1 = PromptBuilder.BuildStage1(item.Requirement, null);
                in1 += TokenEstimator.Estimate(p1.System) + TokenEstimator.Estimate(p1.User);
                n1++;
                if (item.DesignOnly) continue;
                var p2 = PromptBuilder.BuildStage2(item.Requirement, stubDesign + stubDesign + stubDesign, inputs.Catalog.ToPromptText(item.TargetClasses), null);
                in2 += TokenEstimator.Estimate(p2.System) + TokenEstimator.Estimate(p2.User);
                n2++;
            }

            var input = (long)((in1 + in2) * RetryFactor);
            var output = (long)((n1 * Stage1OutputTokens + n2 * Stage2OutputTokens) * RetryFactor * thinkFactor);

            var list = new List<Estimate>();
            foreach (var name in names)
            {
                var p = cfg.Find(name);
                if (p == null) continue;
                list.Add(new Estimate { Profile = name, InputTokens = input, OutputTokens = output, Krw = cfg.Krw(p, input, output), PriceKnown = p.PriceKnown || p.IsLocal });
            }
            return list;
        }

        // ---------------------------------------------------------------- generate

        public static int Generate(ModelConfig cfg, GenerationInputs inputs, GenerateOptions opt, CommandEnvironment env)
        {
            var p = cfg.Find(opt.ProfileName);
            if (p == null) { env.Out.WriteLine("프로필을 찾을 수 없다: " + opt.ProfileName); return 2; }

            if (!p.IsLocal && !p.PriceKnown && !opt.AllowUnpriced)
            {
                env.Out.WriteLine("단가가 등록되지 않은 모델이라 예산 상한(원)이 듣지 않는다: " + p.Model
                    + "\nmodels.json 에 price 를 채우거나, 감수하고 쓰려면 --allow-unpriced true 를 준다");
                return 2;
            }

            var key = "";
            if (!p.IsLocal)
            {
                key = (env.GetEnv(p.ApiKeyEnv) ?? "").Trim();     // 복사할 때 따라온 공백과 줄바꿈은 버린다
                if (string.IsNullOrEmpty(key)) { env.Out.WriteLine("환경 변수 " + p.ApiKeyEnv + " 가 비어 있다"); return 2; }
            }

            var items = inputs.Items(opt.Ids);
            var outDir = Path.Combine(opt.OutDir, p.Name);
            Directory.CreateDirectory(outDir);

            var ledger = new RunLedger { BudgetKrw = opt.BudgetKrw };
            var pipeline = new PipelineOptions { MaxRetries = opt.MaxRetries };
            var batch = new BatchResult { Granularity = opt.Granularity };
            string stopped = null;

            using (var client = new HttpLlmClient(p, cfg, key, env.HandlerFactory(), ledger, Path.Combine(outDir, "raw"), env.Sleep))
            {
                try
                {
                    if (opt.Granularity == CallGranularity.Requirement)
                    {
                        // 한 건씩 처리해서, 중간에 예산이 끊겨도 앞의 결과는 남긴다.
                        foreach (var item in items)
                            batch.Results.Add(GenerationPipeline.Run(client, item.Requirement, inputs.Catalog, item.TargetClasses, item.DesignOnly, pipeline));
                    }
                    else
                    {
                        batch = BatchRunner.Run(client, items, inputs.Catalog, opt.Granularity, pipeline);
                    }
                }
                catch (BudgetExceededException e) { stopped = e.Message; }
                catch (LlmCallException e) { stopped = "호출 실패: " + e.Message; }
            }

            WriteOutputs(p, cfg, inputs, batch, ledger, outDir, stopped, env);
            return stopped == null ? 0 : 3;
        }

        private static void WriteOutputs(ModelProfile p, ModelConfig cfg, GenerationInputs inputs, BatchResult batch, RunLedger ledger,
            string outDir, string stopped, CommandEnvironment env)
        {
            var units = new List<RenderUnit>();
            foreach (var r in batch.Results)
            {
                if (r.Design1.Json != null) File.WriteAllText(Path.Combine(outDir, r.RequirementId + ".design.json"), r.Design1.Json, new UTF8Encoding(false));
                if (r.Plan2.Json != null) File.WriteAllText(Path.Combine(outDir, r.RequirementId + ".plan.json"), r.Plan2.Json, new UTF8Encoding(false));
                if (r.Plan != null) units.Add(new RenderUnit { Plan = r.Plan, Design = r.Design });
            }

            if (units.Count > 0)
            {
                var source = NUnitRenderer.RenderFile("GeneratedTests_" + Ident(p.Name), units, inputs.Catalog,
                    new RenderOptions { ModelTag = p.Name + " (" + p.Model + ")" });
                File.WriteAllText(Path.Combine(outDir, "GeneratedTests_" + Ident(p.Name) + ".cs"), source, new UTF8Encoding(false));
            }

            var md = new StringBuilder();
            md.Append("# 생성 결과: ").Append(p.Name).Append(" (").Append(p.Label).Append(", ").Append(p.Model).Append(")\n\n");
            if (stopped != null) md.Append("**중단됨**: ").Append(stopped).Append("\n\n");
            md.Append("| 요구사항 | 1단계 | 시도 | 2단계 | 시도 | 근거 불일치 | 없는 이름 |\n|---|---|---|---|---|---|---|\n");
            foreach (var r in batch.Results)
            {
                var fb = r.Design1.Feedbacks.Concat(r.Plan2.Feedbacks).ToList();
                md.Append("| ").Append(r.RequirementId).Append(" | ").Append(r.Design1.Ok ? "통과" : "실패").Append(" | ").Append(r.Design1.Attempts)
                  .Append(" | ").Append(r.Plan2.Attempts == 0 ? "-" : r.Plan2.Ok ? "통과" : "실패").Append(" | ").Append(r.Plan2.Attempts)
                  .Append(" | ").Append(fb.Sum(f => Count(f, "명세 본문에 없는"))).Append(" | ").Append(fb.Sum(f => Count(f, "카탈로그에 없")))
                  .Append(" |\n");
            }

            var inTok = ledger.Records.Sum(x => x.InputTokens);
            var outTok = ledger.Records.Sum(x => x.OutputTokens);
            md.Append("\n호출 ").Append(ledger.Records.Count).Append("회, 입력 ").Append(inTok.ToString("N0", CultureInfo.InvariantCulture))
              .Append(" 토큰, 출력 ").Append(outTok.ToString("N0", CultureInfo.InvariantCulture)).Append(" 토큰, 비용 ").Append(Won(ledger.SpentKrw))
              .Append(p.PriceKnown ? "" : " (단가 미설정이라 0원으로 셈)").Append('\n');
            if (ledger.Records.Any(x => x.TokensEstimated)) md.Append("서버가 사용량을 알려주지 않은 호출은 추정값으로 셌다.\n");

            File.WriteAllText(Path.Combine(outDir, "summary.md"), md.ToString(), new UTF8Encoding(false));

            var calls = new StringBuilder();
            foreach (var c in ledger.Records)
                calls.Append("{\"stage\":").Append(Json.Quote(c.Stage)).Append(",\"requirement\":").Append(Json.Quote(c.RequirementId))
                     .Append(",\"attempt\":").Append(c.Attempt).Append(",\"inputTokens\":").Append(c.InputTokens).Append(",\"outputTokens\":").Append(c.OutputTokens)
                     .Append(",\"estimated\":").Append(c.TokensEstimated ? "true" : "false").Append(",\"krw\":").Append(c.Krw.ToString("R", CultureInfo.InvariantCulture))
                     .Append(",\"millis\":").Append(c.Millis).Append(",\"networkRetries\":").Append(c.NetworkRetries).Append("}\n");
            File.WriteAllText(Path.Combine(outDir, "calls.jsonl"), calls.ToString(), new UTF8Encoding(false));

            env.Out.WriteLine(md.ToString());
        }

        private static int Count(string text, string needle)
        {
            var n = 0; var i = 0;
            while ((i = text.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
            return n;
        }

        private static string Ident(string s) => new string(s.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());

        public static string Won(double krw) => Math.Round(krw).ToString("N0", CultureInfo.InvariantCulture) + "원";

        private static string Shorten(string s) => s == null ? "" : (s.Length <= 120 ? s : s.Substring(0, 120) + "…");
    }
}
