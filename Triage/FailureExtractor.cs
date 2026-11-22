using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Testing.Shared.Triage
{
    public sealed class TriageInputException : Exception
    {
        public TriageInputException(string message) : base(message) { }
        public TriageInputException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>
    /// Unity Test Framework 가 쓰는 NUnit3 결과 XML 에서 실패한 시험만 뽑아 분류 입력 묶음으로 만든다.
    /// Report 모듈의 파서와 같은 형식을 읽지만 모듈 독립 원칙 때문에 필요한 부분만 따로 가진다.
    /// </summary>
    public static class FailureExtractor
    {
        /// <summary>메시지, 스택, 출력 각각의 최대 글자 수. 프롬프트가 지나치게 길어지는 것을 막는다.</summary>
        public const int MaxFieldLength = 4000;

        private static readonly Regex RequirementPattern = new Regex(@"^[A-Z]{2,4}-[A-Z0-9]+-\d{2,4}$", RegexOptions.CultureInvariant);

        /// <param name="knownDefectKeys">알려진 결함의 TC ID 또는 시험 전체 이름. 맞는 실패는 KnownDefects 로 따로 둔다.</param>
        public static FailureExtraction Extract(string xml, ICollection<string> knownDefectKeys = null)
        {
            if (string.IsNullOrWhiteSpace(xml))
                throw new TriageInputException("결과 XML 이 비어 있다.");

            XDocument doc;
            try { doc = XDocument.Parse(xml); }
            catch (XmlException e) { throw new TriageInputException("결과 XML 형식이 올바르지 않다: " + e.Message, e); }

            if (doc.Root == null || doc.Root.Name.LocalName != "test-run")
                throw new TriageInputException("test-run 요소가 없다. NUnit3 결과 XML 이 아니다.");

            var known = new HashSet<string>(knownDefectKeys ?? new string[0], StringComparer.OrdinalIgnoreCase);
            var extraction = new FailureExtraction();

            foreach (var element in doc.Root.Descendants("test-case"))
            {
                extraction.Total++;
                var result = (string)element.Attribute("result") ?? "";
                if (result.StartsWith("Passed", StringComparison.Ordinal)) { extraction.Passed++; continue; }
                if (!result.StartsWith("Failed", StringComparison.Ordinal)) { extraction.Skipped++; continue; }

                var input = Read(element);
                var isKnown = known.Contains(input.FullName) || (input.Tc.Length > 0 && known.Contains(input.Tc));
                (isKnown ? extraction.KnownDefects : extraction.Failures).Add(input);
            }

            return extraction;
        }

        private static FailureInput Read(XElement element)
        {
            var input = new FailureInput
            {
                Name = (string)element.Attribute("name") ?? "",
                DurationSeconds = ToDouble((string)element.Attribute("duration")),
            };
            input.FullName = (string)element.Attribute("fullname") ?? input.Name;

            var suites = element.Ancestors("test-suite").Reverse().ToList();
            var assemblySuite = suites.LastOrDefault(s => (string)s.Attribute("type") == "Assembly");
            if (assemblySuite != null) input.Assembly = (string)assemblySuite.Attribute("name") ?? "";

            var owners = new List<XElement>(suites) { element };
            foreach (var owner in owners)
            {
                foreach (var property in PropertiesOf(owner))
                {
                    var name = (string)property.Attribute("name");
                    var value = (string)property.Attribute("value") ?? "";
                    if (name == "Category" && value.Length > 0 && !input.Categories.Contains(value))
                    {
                        input.Categories.Add(value);
                        var id = value.Replace('_', '-');
                        if (RequirementPattern.IsMatch(id) && !input.RequirementIds.Contains(id)) input.RequirementIds.Add(id);
                    }
                }
            }

            for (var i = owners.Count - 1; i >= 0 && input.Tc.Length == 0; i--)
            {
                var tc = PropertiesOf(owners[i]).FirstOrDefault(p => (string)p.Attribute("name") == "TC");
                if (tc != null) input.Tc = (string)tc.Attribute("value") ?? "";
            }

            var failure = element.Element("failure");
            input.Message = Limit((failure?.Element("message")?.Value ?? "").Trim(), input);
            input.StackTrace = Limit((failure?.Element("stack-trace")?.Value ?? "").Trim(), input);
            input.Output = Limit((element.Element("output")?.Value ?? "").Trim(), input);
            return input;
        }

        private static string Limit(string text, FailureInput input)
        {
            if (text.Length <= MaxFieldLength) return text;
            input.Truncated = true;
            return text.Substring(0, MaxFieldLength) + "\n(이하 생략)";
        }

        private static IEnumerable<XElement> PropertiesOf(XElement owner)
        {
            var properties = owner.Element("properties");
            return properties == null ? Enumerable.Empty<XElement>() : properties.Elements("property");
        }

        private static double ToDouble(string value)
        {
            double parsed;
            return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) ? parsed : 0;
        }
    }
}
