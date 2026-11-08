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
  generate --models <models.json> --data <입력 폴더> --profile <이름> [--reqs 아이디,...]
           [--granularity requirement|module|all] [--out out] [--budget-krw 3000] [--retries 2]
           [--allow-unpriced true]   단가 미등록 API 모델을 감수하고 쓸 때만
키는 프로필의 apiKeyEnv 에 적힌 환경 변수에서만 읽는다. 파일, 로그, 출력에는 쓰지 않는다.";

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
                if (!o.TryGetValue("models", out var modelsPath)) { Console.WriteLine("--models 가 필요하다\n" + Usage); return 2; }

                var cfg = ModelConfig.Load(File.ReadAllText(modelsPath, Encoding.UTF8), out var result);
                if (cfg == null) { Console.WriteLine("models.json 오류:\n" + result.ToFeedback()); return 2; }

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
                        var think = o.TryGetValue("think", out var th) ? double.Parse(th, System.Globalization.CultureInfo.InvariantCulture) : 1.0;
                        foreach (var e in Commands.EstimateCosts(cfg, names, inputs, ids, think))
                            Console.WriteLine(e.Profile.PadRight(24) + " 입력 " + e.InputTokens.ToString("N0") + " / 출력 " + e.OutputTokens.ToString("N0")
                                + " 토큰 → " + (e.PriceKnown ? Commands.Won(e.Krw) : "단가 미설정"));
                        Console.WriteLine("출력 토큰은 가정치(1단계 800, 2단계 1200, 재시도 1.3배)다. 실제 사용량과 다를 수 있다.");
                        return 0;
                    }

                    case "generate":
                    {
                        var inputs = GenerationInputs.Load(Require(o, "data"));
                        var opt = new GenerateOptions { ProfileName = Require(o, "profile"), Ids = ids };
                        if (o.TryGetValue("granularity", out var g))
                            opt.Granularity = (CallGranularity)Enum.Parse(typeof(CallGranularity), g, true);
                        if (o.TryGetValue("out", out var od)) opt.OutDir = od;
                        if (o.TryGetValue("budget-krw", out var b)) opt.BudgetKrw = double.Parse(b, System.Globalization.CultureInfo.InvariantCulture);
                        if (o.TryGetValue("retries", out var r)) opt.MaxRetries = int.Parse(r);
                        if (o.TryGetValue("allow-unpriced", out var au)) opt.AllowUnpriced = au == "true";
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
