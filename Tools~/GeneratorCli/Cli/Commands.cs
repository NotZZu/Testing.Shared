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
        public bool EvidenceRefs;           // 1단계 근거를 번호로 고르고 2단계 근거는 TC 설계에서 채움
        public bool PlanPerCase;            // 2단계를 TC 하나씩 호출
        public bool Reasoning;              // TC 단위 2단계에서 reasoning 칸을 먼저 쓰게 함
        public bool? Structured;            // 지정하면 프로필의 structured 값을 덮어씀
        public double? RetryTemperature;    // 재시도마다 올리는 온도 폭
        public bool SeamHints;              // seams.json 의 시험 진입점 분석을 2단계에 넣음
        public string FallbackProfile;      // 요구사항 단위 처리에서 계획을 못 만든 요구사항만 이 프로필로 다시 처리
        public bool PreconditionAssume;     // 사전조건이 있는 TC 는 첫 확인 전에 assume 요구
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
                if (p == null) { env.Out.WriteLine("[실패] " + name + ": models.json에 없는 프로필"); failures++; continue; }

                env.Out.WriteLine("== " + p.Name + " (" + p.Label + ", " + p.Model + ")");
                string key = "";
                if (!p.IsLocal)
                {
                    key = env.GetEnv(p.ApiKeyEnv);
                    if (string.IsNullOrEmpty(key))
                    {
                        env.Out.WriteLine("  [실패] 환경 변수 " + p.ApiKeyEnv + " 비어 있음");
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
                        env.Out.WriteLine("  응답: " + (ok ? "정상" : "JSON 형식 아님: " + Shorten(r.Text)));
                        env.Out.WriteLine("  사용량: 입력 " + rec.InputTokens + ", 출력 " + rec.OutputTokens + (rec.TokensEstimated ? ", 추정값" : "")
                            + ", " + rec.Millis + "ms, " + Won(rec.Krw) + (p.PriceKnown ? "" : ", 단가 없음"));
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

        /// <summary>
        /// 이미 만들어 둔 1단계·2단계 JSON(<아이디>.design.json, <아이디>.plan.json)을 검증하고 시험 코드로 바꾼다. 모델을 부르지 않는다.
        /// 사람이나 다른 도구가 쓴 계획도 같은 검증기와 같은 렌더러를 거치게 하려는 명령이다.
        /// </summary>
        public static int Render(GenerationInputs inputs, string plansDir, string outFile, string className, string modelTag, CommandEnvironment env, bool twin = false)
        {
            var ids = Directory.GetFiles(plansDir, "*.plan.json").Select(f => Path.GetFileName(f).Replace(".plan.json", "")).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var items = inputs.Items(ids).ToDictionary(i => i.Requirement.Id);
            var units = new List<RenderUnit>();
            var unconv = new List<KeyValuePair<string, UnconvertibleItem>>();
            var failed = 0;

            foreach (var id in ids)
            {
                var req = items[id].Requirement;
                var designPath = Path.Combine(plansDir, id + ".design.json");
                if (!File.Exists(designPath)) { env.Out.WriteLine("[실패] " + id + ": " + id + ".design.json 이 없다"); failed++; continue; }

                TcDesign design = null;
                var dv = TcDesignValidator.Validate(Json.Parse(File.ReadAllText(designPath, Encoding.UTF8)), id, req.Stage1Corpus, out design);
                if (!dv.IsValid) { env.Out.WriteLine("[실패] " + id + " 1단계\n" + dv.ToFeedback()); failed++; continue; }

                var corpus = new StringBuilder(req.RowText);
                foreach (var tc in design.TestCases) corpus.Append('\n').Append(tc.EvidenceQuote);

                ExecPlan plan = null;
                var pv = ExecPlanValidator.Validate(Json.Parse(File.ReadAllText(Path.Combine(plansDir, id + ".plan.json"), Encoding.UTF8)),
                    id, design.TestCases.Count, inputs.Catalog, corpus.ToString(), out plan);
                if (!pv.IsValid) { env.Out.WriteLine("[실패] " + id + " 2단계\n" + pv.ToFeedback(40)); failed++; continue; }

                if (plan.Cases.Count > 0) units.Add(new RenderUnit { Plan = plan, Design = design });
                foreach (var u in plan.Unconvertible) unconv.Add(new KeyValuePair<string, UnconvertibleItem>(id, u));
                env.Out.WriteLine("[통과] " + id + ": case " + plan.Cases.Count + ", 변환 불가 " + plan.Unconvertible.Count);
            }

            if (units.Count > 0)
            {
                var source = NUnitRenderer.RenderFile(className, units, inputs.Catalog,
                    new RenderOptions { ModelTag = modelTag, ExtraUsings = inputs.ExtraUsings, ExcludeUsings = inputs.ExcludeUsings });
                File.WriteAllText(outFile, source, new UTF8Encoding(false));
                if (twin)
                {
                    // 약한 시험 탐지: 행동 단계를 뺀 쌍둥이를 따로 렌더. 원본과 쌍둥이가 둘 다 통과하면 약한 시험 의심.
                    var twins = units.Select(u => new RenderUnit { Plan = PlanTwin.WithoutAction(u.Plan), Design = u.Design }).Where(u => u.Plan.Cases.Count > 0).ToList();
                    var twinFile = Path.Combine(Path.GetDirectoryName(outFile) ?? "", Path.GetFileNameWithoutExtension(outFile) + PlanTwin.Suffix + ".cs");
                    if (twins.Count > 0)
                        File.WriteAllText(twinFile, NUnitRenderer.RenderFile(className + PlanTwin.Suffix, twins, inputs.Catalog,
                            new RenderOptions { ModelTag = modelTag + ", 행동 뺀 쌍둥이", ExtraUsings = inputs.ExtraUsings, ExcludeUsings = inputs.ExcludeUsings }), new UTF8Encoding(false));
                    env.Out.WriteLine("쌍둥이 " + twins.Sum(u => u.Plan.Cases.Count) + "개");
                }
            }

            var md = new StringBuilder();
            md.Append("# 렌더링 결과\n\n요구사항 ").Append(ids.Count).Append("건 중 검증 통과 ").Append(ids.Count - failed).Append("건, 실패 ").Append(failed)
              .Append("건. 시험 ").Append(units.Sum(u => u.Plan.Cases.Count)).Append("개, 변환 불가 TC ").Append(unconv.Count).Append("건.\n");
            if (unconv.Count > 0)
            {
                md.Append("\n## 변환 불가 TC\n\n| 요구사항 | TC 순서 | 사유 |\n|---|---|---|\n");
                foreach (var kv in unconv)
                    md.Append("| ").Append(kv.Key).Append(" | ").Append(kv.Value.DesignIndex).Append(" | ").Append(kv.Value.Reason.Replace("|", "/").Replace("\n", " ")).Append(" |\n");
            }
            File.WriteAllText(Path.ChangeExtension(outFile, ".summary.md"), md.ToString(), new UTF8Encoding(false));
            env.Out.WriteLine("시험 " + units.Sum(u => u.Plan.Cases.Count) + "개, 실패 " + failed + "건 → " + outFile);
            return failed == 0 ? 0 : 3;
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
            if (p == null) { env.Out.WriteLine("프로필 없음: " + opt.ProfileName); return 2; }

            if (!p.IsLocal && !p.PriceKnown && !opt.AllowUnpriced)
            {
                env.Out.WriteLine("단가가 등록되지 않은 모델: " + p.Model
                    + "\n예산 상한이 적용되지 않음. models.json에 price를 채우거나 --allow-unpriced true 지정");
                return 2;
            }

            var key = "";
            if (!p.IsLocal)
            {
                key = (env.GetEnv(p.ApiKeyEnv) ?? "").Trim();     // 복사할 때 따라온 공백과 줄바꿈은 버린다
                if (string.IsNullOrEmpty(key)) { env.Out.WriteLine("환경 변수 " + p.ApiKeyEnv + " 비어 있음"); return 2; }
            }

            var items = inputs.Items(opt.Ids);
            var outDir = Path.Combine(opt.OutDir, p.Name);
            Directory.CreateDirectory(outDir);

            var ledger = new RunLedger { BudgetKrw = opt.BudgetKrw };
            var pipeline = new PipelineOptions { MaxRetries = opt.MaxRetries, Structured = opt.Structured ?? p.Structured, EvidenceRefs = opt.EvidenceRefs, PlanPerCase = opt.PlanPerCase, Reasoning = opt.Reasoning,
                RetryTemperature = opt.RetryTemperature, SeamHints = opt.SeamHints, PreconditionAssume = opt.PreconditionAssume };
            var batch = new BatchResult { Granularity = opt.Granularity };
            string stopped = null;
            var clock = System.Diagnostics.Stopwatch.StartNew();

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

            var fallbackNote = (string)null;
            if (stopped == null && !string.IsNullOrEmpty(opt.FallbackProfile) && opt.Granularity == CallGranularity.Requirement)
                stopped = RunFallback(cfg, inputs, opt, items, batch, ledger, pipeline, outDir, env, out fallbackNote);

            clock.Stop();
            WriteOutputs(p, cfg, inputs, batch, ledger, outDir, stopped, env, clock.Elapsed, fallbackNote);
            return stopped == null ? 0 : 3;
        }

        /// <summary>
        /// 대체 모델. 주 모델이 계획을 만들지 못한 요구사항(1단계 실패, 2단계 실패, 시험 case 0개)만 다른 프로필로 처음부터 다시 처리한다.
        /// 대체 결과도 계획이 없으면 주 모델 결과를 그대로 둔다. 모델마다 약한 요구사항 유형이 달라서(E4B 는 여러 객체를 차례로 준비하는 계획) 넣었다.
        /// </summary>
        private static string RunFallback(ModelConfig cfg, GenerationInputs inputs, GenerateOptions opt, IList<BatchItem> items, BatchResult batch,
            RunLedger ledger, PipelineOptions pipeline, string outDir, CommandEnvironment env, out string note)
        {
            note = null;
            var fp = cfg.Find(opt.FallbackProfile);
            if (fp == null) return "대체 프로필 없음: " + opt.FallbackProfile;
            var need = new List<int>();
            for (var i = 0; i < batch.Results.Count && i < items.Count; i++)
                if (!items[i].DesignOnly && NoPlan(batch.Results[i])) need.Add(i);
            if (need.Count == 0) { note = "대체 모델 " + fp.Name + ": 다시 처리할 요구사항 없음"; return null; }

            var key = "";
            if (!fp.IsLocal)
            {
                key = (env.GetEnv(fp.ApiKeyEnv) ?? "").Trim();
                if (string.IsNullOrEmpty(key)) return "환경 변수 " + fp.ApiKeyEnv + " 비어 있음";
            }
            var fpipe = new PipelineOptions { MaxRetries = pipeline.MaxRetries, Structured = opt.Structured ?? fp.Structured, EvidenceRefs = pipeline.EvidenceRefs,
                PlanPerCase = pipeline.PlanPerCase, Reasoning = pipeline.Reasoning, RetryTemperature = pipeline.RetryTemperature, SeamHints = pipeline.SeamHints, PreconditionAssume = pipeline.PreconditionAssume };
            var replaced = new List<string>();
            var kept = new List<string>();
            try
            {
                using (var client = new HttpLlmClient(fp, cfg, key, env.HandlerFactory(), ledger, Path.Combine(outDir, "raw-" + Ident(fp.Name)), env.Sleep))
                {
                    foreach (var i in need)
                    {
                        var item = items[i];
                        var r = GenerationPipeline.Run(client, item.Requirement, inputs.Catalog, item.TargetClasses, item.DesignOnly, fpipe);
                        if (NoPlan(r)) { kept.Add(item.Requirement.Id); continue; }
                        batch.Results[i] = r;
                        replaced.Add(item.Requirement.Id);
                    }
                }
            }
            catch (BudgetExceededException e) { return e.Message; }
            catch (LlmCallException e) { return "대체 모델 호출 실패: " + e.Message; }
            finally
            {
                note = "대체 모델 " + fp.Name + ": 바꿈 " + (replaced.Count == 0 ? "없음" : string.Join(", ", replaced))
                    + (kept.Count == 0 ? "" : ", 대체도 실패 " + string.Join(", ", kept));
            }
            return null;
        }

        private static bool NoPlan(RequirementResult r) => r.Plan == null || r.Plan.Cases.Count == 0;

        /// <summary>
        /// 실행 결과로 고치기. failures 파일은 {"FR-X-001": {"0": "실패 메시지", ...}} 모양(키는 TC 순서).
        /// 실패한 case 만 다시 만들고, 고친 요구사항의 design/plan JSON 을 출력 폴더에 쓴다.
        /// </summary>
        public static int Repair(ModelConfig cfg, GenerationInputs inputs, GenerateOptions opt, string plansDir, string failuresPath, CommandEnvironment env)
        {
            var p = cfg.Find(opt.ProfileName);
            if (p == null || !p.IsLocal) { env.Out.WriteLine("로컬 프로필만 지원: " + opt.ProfileName); return 2; }
            var failures = (Dictionary<string, object>)Json.Parse(File.ReadAllText(failuresPath, Encoding.UTF8));
            var outDir = Path.Combine(opt.OutDir, p.Name);
            Directory.CreateDirectory(outDir);
            var ledger = new RunLedger();
            var pipeline = new PipelineOptions { MaxRetries = opt.MaxRetries, Structured = opt.Structured ?? p.Structured, EvidenceRefs = opt.EvidenceRefs,
                PlanPerCase = true, Reasoning = opt.Reasoning, RetryTemperature = opt.RetryTemperature, SeamHints = opt.SeamHints, PreconditionAssume = opt.PreconditionAssume };

            var ok = 0;
            var remaining = new Dictionary<string, object>();
            using (var client = new HttpLlmClient(p, cfg, "", env.HandlerFactory(), ledger, Path.Combine(outDir, "raw"), env.Sleep))
            {
                foreach (var item in inputs.Items(failures.Keys.ToList()))
                {
                    var id = item.Requirement.Id;
                    var fmap = ((Dictionary<string, object>)failures[id]).ToDictionary(kv => int.Parse(kv.Key), kv => kv.Value as string ?? "");
                    var design = File.ReadAllText(Path.Combine(plansDir, id + ".design.json"), Encoding.UTF8);
                    var plan = File.ReadAllText(Path.Combine(plansDir, id + ".plan.json"), Encoding.UTF8);
                    var r = GenerationPipeline.Repair(client, item.Requirement, inputs.Catalog, item.TargetClasses ?? inputs.TargetClassesOf(id), design, plan, fmap, pipeline);
                    File.WriteAllText(Path.Combine(outDir, id + ".design.json"), design, new UTF8Encoding(false));
                    var full = r.Plan2.Ok && r.Unrepaired.Count == 0;
                    if (r.Plan2.Ok) File.WriteAllText(Path.Combine(outDir, id + ".plan.json"), r.Plan2.Json, new UTF8Encoding(false));
                    if (full) ok++;
                    if (r.Plan2.Ok && r.Unrepaired.Count > 0)
                    {
                        var left = new Dictionary<string, object>();
                        foreach (var i in r.Unrepaired) left[i.ToString()] = fmap[i];
                        remaining[id] = left;
                    }
                    var tag = full ? "[고침] " : r.Plan2.Ok ? "[일부] " : "[실패] ";
                    env.Out.WriteLine(tag + id + (full ? "" : (r.Plan2.Ok ? " 못 고친 TC " + string.Join(",", r.Unrepaired) : "") + ": " + string.Join(" / ", r.Plan2.Feedbacks).Replace("\n", " ")));
                }
            }
            if (remaining.Count > 0) File.WriteAllText(Path.Combine(outDir, "failures.left.json"), Json.ReSerialize(remaining), new UTF8Encoding(false));
            env.Out.WriteLine("고친 요구사항 " + ok + "/" + failures.Count + ", 호출 " + ledger.Records.Count + "회");
            return 0;
        }

        private static void WriteOutputs(ModelProfile p, ModelConfig cfg, GenerationInputs inputs, BatchResult batch, RunLedger ledger,
            string outDir, string stopped, CommandEnvironment env, TimeSpan elapsed = default(TimeSpan), string fallbackNote = null)
        {
            var units = new List<RenderUnit>();
            foreach (var r in batch.Results)
            {
                if (r.Design1.Json != null) File.WriteAllText(Path.Combine(outDir, r.RequirementId + ".design.json"), r.Design1.Json, new UTF8Encoding(false));
                if (r.Plan2.Json != null) File.WriteAllText(Path.Combine(outDir, r.RequirementId + ".plan.json"), r.Plan2.Json, new UTF8Encoding(false));
                if (r.Plan != null && r.Plan.Cases.Count > 0) units.Add(new RenderUnit { Plan = r.Plan, Design = r.Design });
            }

            string source = null, codeName = null;
            if (units.Count > 0)
            {
                codeName = "GeneratedTests_" + Ident(p.Name) + ".cs";
                source = NUnitRenderer.RenderFile("GeneratedTests_" + Ident(p.Name), units, inputs.Catalog,
                    new RenderOptions { ModelTag = p.Name == p.Model ? p.Name : p.Name + ", " + p.Model, ExtraUsings = inputs.ExtraUsings, ExcludeUsings = inputs.ExcludeUsings });
                File.WriteAllText(Path.Combine(outDir, codeName), source, new UTF8Encoding(false));
            }

            var md = new StringBuilder();
            md.Append("# 생성 결과 ").Append(p.Name).Append("\n\n회사 ").Append(p.Label).Append(", 모델 ").Append(p.Model).Append("\n\n");
            if (stopped != null) md.Append("중단됨: ").Append(stopped).Append("\n\n");
            if (fallbackNote != null) md.Append(fallbackNote).Append("\n\n");
            md.Append("| 요구사항 | 1단계 | 시도 | 2단계 | 시도 | 근거 불일치 | 없는 이름 |\n|---|---|---|---|---|---|---|\n");
            foreach (var r in batch.Results)
            {
                var fb = r.Design1.Feedbacks.Concat(r.Plan2.Feedbacks).ToList();
                md.Append("| ").Append(r.RequirementId).Append(" | ").Append(r.Design1.Ok ? "통과" : "실패").Append(" | ").Append(r.Design1.Attempts)
                  .Append(" | ").Append(r.Plan2.Attempts == 0 ? "-" : r.Plan2.Ok ? (r.Plan != null && r.Plan.Cases.Count == 0 ? "변환 불가" : "통과") : "실패").Append(" | ").Append(r.Plan2.Attempts)
                  .Append(" | ").Append(fb.Sum(f => Count(f, "명세 본문에 없는"))).Append(" | ").Append(fb.Sum(f => Count(f, "카탈로그에 없")))
                  .Append(" |\n");
            }

            var unconv = batch.Results.Where(r => r.Plan != null && r.Plan.Unconvertible.Count > 0).ToList();
            if (unconv.Count > 0)
            {
                md.Append("\n## 변환 불가 TC\n\n| 요구사항 | TC 순서 | 사유 |\n|---|---|---|\n");
                foreach (var r in unconv)
                    foreach (var u in r.Plan.Unconvertible)
                        md.Append("| ").Append(r.RequirementId).Append(" | ").Append(u.DesignIndex).Append(" | ").Append(u.Reason.Replace("|", "/").Replace("\n", " ")).Append(" |\n");
            }

            var inTok = ledger.Records.Sum(x => x.InputTokens);
            var outTok = ledger.Records.Sum(x => x.OutputTokens);
            md.Append("\n호출 ").Append(ledger.Records.Count).Append("회, 입력 ").Append(inTok.ToString("N0", CultureInfo.InvariantCulture))
              .Append(" 토큰, 출력 ").Append(outTok.ToString("N0", CultureInfo.InvariantCulture)).Append(" 토큰, 비용 ").Append(Won(ledger.SpentKrw))
              .Append(p.PriceKnown ? "" : ", 단가가 없어 0원으로 계산").Append('\n');
            if (ledger.Records.Any(x => x.TokensEstimated)) md.Append("사용량을 알려주지 않은 호출은 추정값으로 계산함.\n");
            if (elapsed > TimeSpan.Zero)
            {
                md.Append("총 소요 ").Append((int)elapsed.TotalMinutes).Append("분 ").Append(elapsed.Seconds).Append("초");
                if (ledger.Records.Count > 0)
                    md.Append(", 호출당 평균 ").Append((ledger.Records.Average(x => (double)x.Millis) / 1000.0).ToString("0.0", CultureInfo.InvariantCulture)).Append("초");
                md.Append('\n');
            }

            var head = md.ToString();
            File.WriteAllText(Path.Combine(outDir, "summary.md"),
                head + BuildDetails(batch.Results, source, codeName, Encoding.UTF8.GetByteCount(head)), new UTF8Encoding(false));

            var calls = new StringBuilder();
            foreach (var c in ledger.Records)
                calls.Append("{\"stage\":").Append(Json.Quote(c.Stage)).Append(",\"requirement\":").Append(Json.Quote(c.RequirementId))
                     .Append(",\"attempt\":").Append(c.Attempt).Append(",\"inputTokens\":").Append(c.InputTokens).Append(",\"outputTokens\":").Append(c.OutputTokens)
                     .Append(",\"estimated\":").Append(c.TokensEstimated ? "true" : "false").Append(",\"krw\":").Append(c.Krw.ToString("R", CultureInfo.InvariantCulture))
                     .Append(",\"millis\":").Append(c.Millis).Append(",\"networkRetries\":").Append(c.NetworkRetries).Append("}\n");
            File.WriteAllText(Path.Combine(outDir, "calls.jsonl"), calls.ToString(), new UTF8Encoding(false));

            env.Out.WriteLine(md.ToString());
        }

        public const int SummaryLimitBytes = 900000;     // GitHub 요약은 단계당 1 MiB 까지

        /// <summary>요약 뒤에 붙일 실패 요구사항 표, TC 설계 표, 생성 코드. 용량이 모자라면 해당 구역을 빼고 한 줄만 남긴다.</summary>
        public static string BuildDetails(IEnumerable<RequirementResult> results, string code, string codeName, int usedBytes, int limitBytes = SummaryLimitBytes)
        {
            var list = results.ToList();
            var left = limitBytes - usedBytes;
            var sb = new StringBuilder();

            void Put(string title, string body, string omitted)
            {
                if (body == null) return;
                var text = "\n## " + title + "\n\n" + body;
                var size = Encoding.UTF8.GetByteCount(text);
                if (size > left) { text = "\n" + omitted + "\n"; size = Encoding.UTF8.GetByteCount(text); }
                sb.Append(text);
                left -= size;
            }

            Put("실패 요구사항", FailureTable(list), "실패 요구사항 표 생략. 용량 초과, Artifacts 참고.");
            Put("TC 설계", DesignTable(list), "TC 설계 표 생략. 용량 초과, Artifacts 참고.");
            Put("생성 코드", CodeBlock(code, codeName), "생성 코드 생략. 용량 초과, Artifacts 참고.");
            return sb.ToString();
        }

        private static string FailureTable(List<RequirementResult> list)
        {
            var rows = new StringBuilder();
            foreach (var r in list)
            {
                StageReport st = null; string stage = null;
                if (!r.Design1.Ok) { st = r.Design1; stage = "1단계"; }
                else if (r.Plan2.Attempts > 0 && !r.Plan2.Ok) { st = r.Plan2; stage = "2단계"; }
                if (st == null) continue;
                var reason = st.Attempts == 0 ? "호출 전 중단" : st.Feedbacks.Count > 0 ? st.Feedbacks[st.Feedbacks.Count - 1] : "";
                rows.Append("| ").Append(Cell(r.RequirementId, 40)).Append(" | ").Append(stage).Append(" | ").Append(Cell(reason, 300)).Append(" |\n");
            }
            return rows.Length == 0 ? null : "| 요구사항 | 단계 | 사유 |\n|---|---|---|\n" + rows;
        }

        private static string DesignTable(List<RequirementResult> list)
        {
            var rows = new StringBuilder();
            var n = 0;
            foreach (var r in list)
            {
                if (r.Design == null) continue;
                foreach (var tc in r.Design.TestCases)
                {
                    n++;
                    rows.Append("| ").Append(Cell(r.RequirementId, 40)).Append(" | ").Append(Cell(tc.Title, 120)).Append(" | ").Append(Cell(tc.Technique, 20))
                        .Append(" | ").Append(Cell(tc.Priority, 10)).Append(" | ").Append(Cell(tc.Expected, 200)).Append(" |\n");
                }
            }
            return n == 0 ? null
                : "<details>\n<summary>TC " + n + "건</summary>\n\n| 요구사항 | 제목 | 기법 | 우선순위 | 기대 결과 |\n|---|---|---|---|---|\n" + rows + "\n</details>\n";
        }

        private static string CodeBlock(string code, string codeName)
        {
            if (string.IsNullOrWhiteSpace(code)) return null;
            int run = 0, cur = 0;                      // 코드 안의 백틱 줄보다 긴 울타리를 쓴다
            foreach (var ch in code) { if (ch == '`') { cur++; if (cur > run) run = cur; } else cur = 0; }
            var fence = new string('`', Math.Max(3, run + 1));
            return "<details>\n<summary>" + codeName + "</summary>\n\n" + fence + "csharp\n" + code.TrimEnd() + "\n" + fence + "\n\n</details>\n";
        }

        private static string Cell(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var t = s.Length <= max ? s : s.Substring(0, max) + "…";
            return t.Replace("\r", " ").Replace("\n", " ").Replace("|", "\\|").Replace("<", "&lt;").Replace(">", "&gt;");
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
