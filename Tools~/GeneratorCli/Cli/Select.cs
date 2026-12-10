using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Testing.Shared.Generator.Cli
{
    /// <summary>요구사항 하나에 대한 한 후보의 실행 결과.</summary>
    public sealed class CandidateScore
    {
        public int Tests;     // 시험 수
        public int Good;      // 통과했고 쌍둥이(행동을 뺀 사본)는 실패한 시험
        public int Weak;      // 통과했지만 쌍둥이도 통과한 시험
    }

    /// <summary>
    /// 여러 후보(같은 요구사항을 다른 모델, 설정으로 만든 실행 계획)를 실행 결과로 비교해 요구사항마다 하나를 고른다.
    /// 의미 있는 통과가 많은 후보, 같으면 약한 시험이 적은 후보, 같으면 앞 후보를 고른다.
    /// </summary>
    public static class CandidateSelector
    {
        /// <summary>NUnit 결과 XML 에서 요구사항별 점수를 만든다. 쌍둥이 시험은 클래스와 이름 끝에 _NoAct 가 붙은 시험이다.</summary>
        public static Dictionary<string, CandidateScore> Score(string nunitXml)
        {
            var doc = XDocument.Parse(nunitXml);
            var cases = new Dictionary<(string cls, string name), (string result, string tc)>();
            foreach (var tc in doc.Descendants("test-case"))
            {
                var cls = ((string)tc.Attribute("classname") ?? "").Split('.').Last();
                var tcId = tc.Descendants("property").FirstOrDefault(p => (string)p.Attribute("name") == "Tc" || (string)p.Attribute("name") == "TC");
                cases[(cls, (string)tc.Attribute("name") ?? "")] = ((string)tc.Attribute("result") ?? "", tcId == null ? "" : (string)tcId.Attribute("value") ?? "");
            }

            var scores = new Dictionary<string, CandidateScore>();
            foreach (var kv in cases)
            {
                if (kv.Key.cls.EndsWith("_NoAct", StringComparison.Ordinal)) continue;
                var m = Regex.Match(kv.Value.tc, @"^GEN-(.+)-\d+$");
                if (!m.Success) continue;
                var rid = m.Groups[1].Value;
                if (!scores.TryGetValue(rid, out var s)) scores[rid] = s = new CandidateScore();
                s.Tests++;
                if (kv.Value.result != "Passed") continue;
                var twinPassed = cases.TryGetValue((kv.Key.cls + "_NoAct", kv.Key.name + "_NoAct"), out var tw) && tw.result == "Passed";
                if (twinPassed) s.Weak++; else s.Good++;
            }
            return scores;
        }

        /// <summary>요구사항마다 고른 후보의 순번. 계획이 있는 후보만 대상이다.</summary>
        public static Dictionary<string, int> Choose(IReadOnlyList<Dictionary<string, CandidateScore>> scores, IReadOnlyList<ISet<string>> planned)
        {
            var ids = planned.SelectMany(p => p).Distinct().OrderBy(x => x, StringComparer.Ordinal);
            var choice = new Dictionary<string, int>();
            foreach (var id in ids)
            {
                int best = -1; (int good, int weak) bestKey = (-1, 0);
                for (var k = 0; k < scores.Count; k++)
                {
                    if (!planned[k].Contains(id)) continue;
                    var s = scores[k].TryGetValue(id, out var v) ? v : new CandidateScore();
                    var key = (s.Good, -s.Weak);
                    if (best < 0 || key.Good > bestKey.good || (key.Good == bestKey.good && key.Item2 > bestKey.weak)) { best = k; bestKey = (key.Good, key.Item2); }
                }
                if (best >= 0) choice[id] = best;
            }
            return choice;
        }

        /// <summary>select 명령: 후보 계획 폴더와 결과 XML 을 받아 고른 계획을 out 폴더에 복사한다.</summary>
        public static int Run(IReadOnlyList<string> planDirs, IReadOnlyList<string> resultFiles, string outDir)
        {
            if (planDirs.Count != resultFiles.Count) throw new ArgumentException("--candidates 와 --results 의 개수가 다르다");
            var scores = resultFiles.Select(f => Score(File.ReadAllText(f))).ToList();
            var planned = planDirs.Select(d => (ISet<string>)new HashSet<string>(
                Directory.GetFiles(d, "*.plan.json").Select(f => Path.GetFileName(f).Replace(".plan.json", "")))).ToList();
            var choice = Choose(scores, planned);
            Directory.CreateDirectory(outDir);
            int good = 0, weak = 0, tests = 0;
            foreach (var kv in choice)
            {
                foreach (var suffix in new[] { ".plan.json", ".design.json" })
                {
                    var src = Path.Combine(planDirs[kv.Value], kv.Key + suffix);
                    if (File.Exists(src)) File.Copy(src, Path.Combine(outDir, kv.Key + suffix), true);
                }
                if (scores[kv.Value].TryGetValue(kv.Key, out var s)) { good += s.Good; weak += s.Weak; tests += s.Tests; }
            }
            Console.WriteLine("요구사항 " + choice.Count + "건, 후보별 선택 " + string.Join(", ", Enumerable.Range(0, planDirs.Count).Select(k => k + ":" + choice.Values.Count(v => v == k)))
                + ", 예상 시험 " + tests + " 의미 있는 통과 " + good + " 약함 " + weak);
            return 0;
        }
    }
}
