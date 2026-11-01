using System;
using System.IO;
using System.Text;
using Testing.Shared.Report;

namespace Testing.Shared.Report.Cli
{
    /// <summary>
    /// 사용법: Testing.Shared.Report.Cli --xml 결과.xml [--known 알려진결함.txt] [--spec 명세서.md | --requirements 목록.txt]
    ///        [--id-pattern 정규식] [--title 제목] [--out 보고서.md] [--fail-on-new]
    /// 종료 코드: 0 정상(기본은 판정과 무관), 1 --fail-on-new 이고 새 실패/시험 없음, 2 입력 오류.
    /// </summary>
    public static class Program
    {
        public static int Main(string[] args)
        {
            string xml = null, known = null, spec = null, requirements = null, title = null, output = null, idPattern = null;
            var failOnNew = false;

            try
            {
                for (var i = 0; i < args.Length; i++)
                {
                    switch (args[i])
                    {
                        case "--xml": xml = Next(args, ref i); break;
                        case "--known": known = Next(args, ref i); break;
                        case "--spec": spec = Next(args, ref i); break;
                        case "--requirements": requirements = Next(args, ref i); break;
                        case "--id-pattern": idPattern = Next(args, ref i); break;
                        case "--title": title = Next(args, ref i); break;
                        case "--out": output = Next(args, ref i); break;
                        case "--fail-on-new": failOnNew = true; break;
                        case "-h":
                        case "--help": Console.WriteLine(Usage); return 0;
                        default: throw new ReportException("알 수 없는 옵션: " + args[i]);
                    }
                }
                if (xml == null) throw new ReportException("--xml 이 필요하다.");
                if (spec != null && requirements != null) throw new ReportException("--spec 과 --requirements 는 함께 쓸 수 없다.");

                var run = NUnitXmlParser.Parse(ReadText(xml));
                var knownList = known == null ? null : KnownDefectList.Parse(ReadText(known));
                RequirementCatalog catalog = null;
                if (spec != null) catalog = RequirementCatalog.FromText(ReadText(spec), idPattern);
                if (requirements != null) catalog = RequirementCatalog.FromText(ReadText(requirements), idPattern);

                var report = ReportBuilder.Build(run, knownList, catalog, title ?? "시험 결과");
                var markdown = MarkdownRenderer.Render(report);

                if (output == null) Console.Out.Write(markdown);
                else File.WriteAllText(output, markdown, new UTF8Encoding(false));

                Console.Error.WriteLine("판정: " + MarkdownRenderer.VerdictText(report.Verdict)
                    + " (전체 " + report.Total + ", 통과 " + report.Passed + ", 실패 " + report.Failed
                    + ", 새 실패 " + report.NewFailures.Count + ")");

                if (failOnNew && (report.Verdict == Verdict.Failed || report.Verdict == Verdict.NoTests)) return 1;
                return 0;
            }
            catch (ReportException e)
            {
                Console.Error.WriteLine("[오류] " + e.Message);
                Console.Error.WriteLine(Usage);
                return 2;
            }
            catch (IOException e)
            {
                Console.Error.WriteLine("[오류] 파일을 읽거나 쓸 수 없다: " + e.Message);
                return 2;
            }
        }

        private const string Usage =
            "사용법: Testing.Shared.Report.Cli --xml 결과.xml [--known 알려진결함.txt] [--spec 명세서.md | --requirements 목록.txt] [--id-pattern 정규식] [--title 제목] [--out 보고서.md] [--fail-on-new]";

        private static string Next(string[] args, ref int i)
        {
            if (i + 1 >= args.Length) throw new ReportException(args[i] + " 뒤에 값이 필요하다.");
            i++;
            return args[i];
        }

        private static string ReadText(string path)
        {
            if (!File.Exists(path)) throw new ReportException("파일이 없다: " + path);
            return File.ReadAllText(path, Encoding.UTF8);
        }
    }
}
