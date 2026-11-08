using System;
using System.Collections.Generic;

namespace Testing.Shared.Generator
{
    public sealed class TcCase
    {
        public string Title;
        public string Technique;
        public string Priority;
        public string Precondition;
        public List<string> Steps = new List<string>();
        public string TestData;
        public string Expected;
        public string EvidenceQuote;
    }

    /// <summary>1단계 결과: 요구사항 1건의 TC 설계.</summary>
    public sealed class TcDesign
    {
        public string RequirementId;
        public List<TcCase> TestCases = new List<TcCase>();
    }

    public static class TcDesignValidator
    {
        public static readonly string[] Techniques =
            { "경계값 분석", "동등 분할", "상태 전이", "결정 테이블", "오류 추측", "명세 기반" };

        public static readonly string[] Priorities = { "High", "Medium", "Low" };

        public const int MaxCases = 8;

        /// <summary>
        /// 모델이 낸 TC 설계 JSON 을 검사한다.
        /// corpus 는 프롬프트에 준 명세 본문이다. 근거 문구는 여기서만 인용할 수 있다.
        /// </summary>
        public static ValidationResult Validate(object json, string expectedRequirementId, string corpus, out TcDesign design)
        {
            var result = new ValidationResult();
            var c = new Checker(result);
            design = null;

            var root = c.Object(json, "$", new[] { "requirementId", "testCases" }, new string[0]);
            if (root == null) return result;

            var normalizedCorpus = SpecText.Normalize(corpus);
            var parsed = new TcDesign();

            parsed.RequirementId = c.String(root, "requirementId", "$");
            if (parsed.RequirementId != null && parsed.RequirementId != expectedRequirementId)
                result.Add("$.requirementId", "요청한 요구사항(" + expectedRequirementId + ")과 다르다: " + parsed.RequirementId);

            var cases = c.Array(root, "testCases", "$", 1, MaxCases);
            if (cases != null)
            {
                for (var i = 0; i < cases.Count; i++)
                {
                    var path = "testCases[" + i + "]";
                    var o = c.Object(cases[i], path,
                        new[] { "title", "technique", "priority", "precondition", "steps", "testData", "expected", "evidence" },
                        new string[0]);
                    if (o == null) continue;

                    var tc = new TcCase
                    {
                        Title = c.String(o, "title", path),
                        Technique = c.String(o, "technique", path),
                        Priority = c.String(o, "priority", path),
                        Precondition = c.String(o, "precondition", path, 0),
                        TestData = c.String(o, "testData", path, 0),
                        Expected = c.String(o, "expected", path),
                    };

                    if (tc.Technique != null && Array.IndexOf(Techniques, tc.Technique) < 0)
                        result.Add(path + ".technique", "허용값이 아니다(" + string.Join(", ", Techniques) + "): " + tc.Technique);
                    if (tc.Priority != null && Array.IndexOf(Priorities, tc.Priority) < 0)
                        result.Add(path + ".priority", "허용값이 아니다(High, Medium, Low): " + tc.Priority);

                    var steps = c.Array(o, "steps", path, 1, 30);
                    if (steps != null)
                    {
                        for (var s = 0; s < steps.Count; s++)
                        {
                            if (steps[s] is string text && text.Length > 0) tc.Steps.Add(text);
                            else result.Add(path + ".steps[" + s + "]", "비어 있지 않은 문자열이어야 한다");
                        }
                    }

                    if (o.TryGetValue("evidence", out var ev))
                    {
                        var evPath = path + ".evidence";
                        var evObj = c.Object(ev, evPath, new[] { "quote" }, new string[0]);
                        if (evObj != null)
                        {
                            tc.EvidenceQuote = c.String(evObj, "quote", evPath, 3);
                            if (tc.EvidenceQuote != null && !SpecText.ContainsQuote(normalizedCorpus, tc.EvidenceQuote))
                                result.Add(evPath + ".quote", "명세 본문에 없는 문구다. 제공한 명세에서 글자 그대로 인용해야 한다: \"" + Shorten(tc.EvidenceQuote) + "\"");
                        }
                    }

                    parsed.TestCases.Add(tc);
                }
            }

            if (result.IsValid) design = parsed;
            return result;
        }

        internal static string Shorten(string s)
        {
            return s.Length <= 40 ? s : s.Substring(0, 40) + "…";
        }
    }
}
