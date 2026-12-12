using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Testing.Shared.Generator.Cli
{
    public static class Program
    {
        private const string Usage =
@"사용법
  doctor   --models <models.json> [--profile a,b]
  estimate --models <models.json> --data <입력 폴더> [--reqs 아이디,...] [--profile a,b] [--think 1]
  generate --models <models.json> --data <입력 폴더> --profile <이름> [--reqs 아이디,...] [--fallback <이름>]
           [--granularity requirement|module|all] [--out out] [--budget-krw 3000] [--retries 2]
           [--allow-unpriced true] [--knowledge <참고 지식 파일>]
           [--evidence-ref true] [--plan-per-case true] [--reasoning true] [--structured true|false] [--seam-hints true] [--retry-temperature 0.3] [--examples <검증된 case 모음>] [--source <게임 소스 폴더>]
           (작은 로컬 모델용: 근거 번호 선택, TC 단위 2단계 호출, 준비 순서 먼저 쓰기, JSON 스키마 강제)
  render   --data <입력 폴더> --plans <JSON 폴더> --out <파일.cs> [--class 이름] [--model-tag 표시] [--assume-as-assert true]
           (모델 호출 없이 <아이디>.design.json, <아이디>.plan.json 을 검증하고 시험 코드로 바꿈)
  select   --candidates <계획 폴더,...> --results <결과 XML,...> --out <폴더>
           (요구사항마다 실행 결과의 의미 있는 통과가 많은 후보 계획을 고름. 같으면 약한 시험이 적은 쪽, 같으면 앞 후보)
  repair   (generate 와 같은 인자) --plans <JSON 폴더> --failures <실패.json>
           (Unity 실행에서 실패한 case 만 실패 메시지를 주고 다시 만든다. 로컬 프로필 전용)
  prompt2  --data <입력 폴더> --plans <JSON 폴더> --reqs 아이디,...  (2단계 프롬프트를 그대로 출력. 모델 호출 없음)
키는 프로필의 apiKeyEnv 환경 변수에서만 읽고 파일, 로그, 출력에는 쓰지 않음.";

        private static readonly string[] PilotIds =
            { "FR-FRESH-001", "FR-FRESH-002", "FR-COOK-003", "FR-DROP-017", "FR-INT-007", "FR-FRESH-005" };

        public static int Main(string[] args)
        {
            try
            {
                Console.OutputEncoding = new UTF8Encoding(false);
                if (args.Length == 0) { Console.WriteLine(Usage); return 2; }

                var cmd = args[0];
                var o = ParseOptions(args.Skip(1).ToArray());
                if (o.TryGetValue("knowledge", out var knowledgePath))
                    PromptBuilder.Knowledge = File.ReadAllText(knowledgePath, Encoding.UTF8);

                if (cmd == "prompt2")
                {
                    var pin = GenerationInputs.Load(Require(o, "data"));
                    var pdir = Require(o, "plans");
                    foreach (var item in pin.Items(o["reqs"].Split(',')))
                    {
                        var dj = File.ReadAllText(Path.Combine(pdir, item.Requirement.Id + ".design.json"), Encoding.UTF8);
                        var classes = pin.TargetClassesOf(item.Requirement.Id);
                        var text = pin.Catalog.ToPromptText(classes);
                        if (classes.Any(c => c == "PlayerDropThrow" || c == "PlayerInteraction" || c == "PlayerCharacter") && !classes.Contains("FakeIntentSource"))
                            text += pin.Catalog.ToPromptText(new[] { "FakeIntentSource" });
                        var pr = PromptBuilder.BuildStage2(item.Requirement, dj, text, null);
                        Console.WriteLine("#### " + item.Requirement.Id + " classes=" + string.Join(",", classes) + "\n" + pr.User);
                    }
                    return 0;
                }

                if (cmd == "select")
                    return CandidateSelector.Run(Require(o, "candidates").Split(','), Require(o, "results").Split(','), Require(o, "out"));

                if (cmd == "render")
                {
                    var rinputs = GenerationInputs.Load(Require(o, "data"));
                    var outFile = Require(o, "out");
                    var className = o.TryGetValue("class", out var cn) ? cn : Path.GetFileNameWithoutExtension(outFile);
                    var tag = o.TryGetValue("model-tag", out var mt) ? mt : "";
                    NUnitRenderer.AssumeAsAssert = o.TryGetValue("assume-as-assert", out var aa) && aa == "true";
                    return Commands.Render(rinputs, Require(o, "plans"), outFile, className, tag, new CommandEnvironment(), o.TryGetValue("twin", out var tw) && tw == "true");
                }
                if (!o.TryGetValue("models", out var modelsPath)) { Console.WriteLine("--models 필요\n" + Usage); return 2; }

                var cfg = ModelConfig.Load(File.ReadAllText(modelsPath, Encoding.UTF8), out var result);
                if (cfg == null) { Console.WriteLine("models.json 오류\n" + result.ToFeedback()); return 2; }

                var env = new CommandEnvironment();
                var names = o.TryGetValue("profile", out var pn) ? pn.Split(',').ToList() : cfg.Profiles.Select(p => p.Name).ToList();
                var ids = o.TryGetValue("reqs", out var rq) ? rq.Split(',').ToList() : PilotIds.ToList();

                switch (cmd)
                {
                    case "doctor":
                        return Commands.Doctor(cfg, names, env);

                    case "estimate":
                    {
                        var inputs = GenerationInputs.Load(Require(o, "data"));
                        if (o.TryGetValue("examples", out var exPath)) inputs.LoadExamples(exPath); if (o.TryGetValue("source", out var srcDir)) inputs.LoadSource(srcDir);
                        var think = o.TryGetValue("think", out var th) ? double.Parse(th, System.Globalization.CultureInfo.InvariantCulture) : 1.0;
                        foreach (var e in Commands.EstimateCosts(cfg, names, inputs, ids, think))
                            Console.WriteLine(e.Profile.PadRight(24) + " 입력 " + e.InputTokens.ToString("N0") + " / 출력 " + e.OutputTokens.ToString("N0")
                                + " 토큰 → " + (e.PriceKnown ? Commands.Won(e.Krw) : "단가 없음"));
                        Console.WriteLine("출력 토큰 가정: 1단계 800, 2단계 1200, 재시도 1.3배. 실제 사용량과 다를 수 있음.");
                        return 0;
                    }

                    case "repair":
                    case "generate":
                    {
                        var inputs = GenerationInputs.Load(Require(o, "data"));
                        if (o.TryGetValue("examples", out var exPath)) inputs.LoadExamples(exPath); if (o.TryGetValue("source", out var srcDir)) inputs.LoadSource(srcDir);
                        var opt = new GenerateOptions { ProfileName = Require(o, "profile"), Ids = ids };
                        if (o.TryGetValue("granularity", out var g))
                            opt.Granularity = (CallGranularity)Enum.Parse(typeof(CallGranularity), g, true);
                        if (o.TryGetValue("out", out var od)) opt.OutDir = od;
                        if (o.TryGetValue("budget-krw", out var b)) opt.BudgetKrw = double.Parse(b, System.Globalization.CultureInfo.InvariantCulture);
                        if (o.TryGetValue("retries", out var r)) opt.MaxRetries = int.Parse(r);
                        if (o.TryGetValue("allow-unpriced", out var au)) opt.AllowUnpriced = au == "true";
                        if (o.TryGetValue("evidence-ref", out var er)) opt.EvidenceRefs = er == "true";
                        if (o.TryGetValue("plan-per-case", out var ppc)) opt.PlanPerCase = ppc == "true";
                        if (o.TryGetValue("reasoning", out var rs)) opt.Reasoning = rs == "true";
                        if (o.TryGetValue("structured", out var st)) opt.Structured = st == "true";
                        if (o.TryGetValue("seam-hints", out var sh)) opt.SeamHints = sh == "true";
                        if (o.TryGetValue("fallback", out var fbp)) opt.FallbackProfile = fbp;
                        if (o.TryGetValue("retry-temperature", out var rt)) opt.RetryTemperature = double.Parse(rt, System.Globalization.CultureInfo.InvariantCulture);
                        if (cmd == "repair") return Commands.Repair(cfg, inputs, opt, Require(o, "plans"), Require(o, "failures"), env);
                        return Commands.Generate(cfg, inputs, opt, env);
                    }

                    default:
                        Console.WriteLine(Usage);
                        return 2;
                }
            }
            catch (Exception e) when (e is ArgumentException || e is FileNotFoundException || e is DirectoryNotFoundException || e is FormatException)
            {
                Console.WriteLine("오류: " + e.Message);
                return 2;
            }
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
