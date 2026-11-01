using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml;
using System.Xml.Linq;

namespace Testing.Shared.Report
{
    /// <summary>입력 형식이 잘못되었을 때(빈 문자열, XML 아님, test-run 아님 등).</summary>
    public sealed class ReportException : Exception
    {
        public ReportException(string message) : base(message) { }
        public ReportException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>
    /// Unity Test Framework 가 -testResults 로 쓰는 NUnit3 형식 XML 을 읽는다.
    /// Category 는 시험 자신뿐 아니라 클래스·어셈블리 수준에 붙은 것도 모아 준다.
    /// </summary>
    public static class NUnitXmlParser
    {
        public static TestRunResult Parse(string xml)
        {
            if (string.IsNullOrWhiteSpace(xml))
                throw new ReportException("결과 XML 이 비어 있다.");

            XDocument doc;
            try
            {
                doc = XDocument.Parse(xml);
            }
            catch (XmlException e)
            {
                throw new ReportException("결과 XML 형식이 올바르지 않다: " + e.Message, e);
            }

            var root = doc.Root;
            if (root == null || root.Name.LocalName != "test-run")
                throw new ReportException("test-run 요소가 없다. NUnit3 결과 XML 이 아니다.");

            var run = new TestRunResult
            {
                StartTime = (string)root.Attribute("start-time") ?? "",
                DurationSeconds = ToDouble((string)root.Attribute("duration"))
            };

            foreach (var element in root.Descendants("test-case"))
                run.Cases.Add(ReadCase(element));

            return run;
        }

        private static CaseResult ReadCase(XElement element)
        {
            var result = new CaseResult
            {
                FullName = (string)element.Attribute("fullname") ?? (string)element.Attribute("name") ?? "",
                Name = (string)element.Attribute("name") ?? "",
                Outcome = ToOutcome((string)element.Attribute("result")),
                DurationSeconds = ToDouble((string)element.Attribute("duration")),
                Tc = "",
                Assembly = ""
            };

            // 바깥에서 안쪽 순서로: 어셈블리 → 클래스 → 시험
            var suites = element.Ancestors("test-suite").Reverse().ToList();
            var assemblySuite = suites.LastOrDefault(s => (string)s.Attribute("type") == "Assembly");
            if (assemblySuite != null)
                result.Assembly = (string)assemblySuite.Attribute("name") ?? "";

            var owners = new List<XElement>(suites) { element };
            foreach (var owner in owners)
            {
                foreach (var property in PropertiesOf(owner))
                {
                    var name = (string)property.Attribute("name");
                    var value = (string)property.Attribute("value") ?? "";
                    if (name == "Category" && value.Length > 0 && !result.Categories.Contains(value))
                        result.Categories.Add(value);
                }
            }

            // TC 는 시험 자신의 값을 우선하고, 없으면 가장 가까운 바깥쪽 값을 쓴다.
            for (var i = owners.Count - 1; i >= 0 && result.Tc.Length == 0; i--)
            {
                var tc = PropertiesOf(owners[i]).FirstOrDefault(p => (string)p.Attribute("name") == "TC");
                if (tc != null)
                    result.Tc = (string)tc.Attribute("value") ?? "";
            }

            var failure = element.Element("failure");
            var reason = element.Element("reason");
            var messageSource = failure != null ? failure.Element("message") : (reason != null ? reason.Element("message") : null);
            result.Message = messageSource != null ? messageSource.Value.Trim() : "";
            result.StackTrace = failure != null && failure.Element("stack-trace") != null ? failure.Element("stack-trace").Value.Trim() : "";

            return result;
        }

        private static IEnumerable<XElement> PropertiesOf(XElement owner)
        {
            var properties = owner.Element("properties");
            return properties == null ? Enumerable.Empty<XElement>() : properties.Elements("property");
        }

        private static TestOutcome ToOutcome(string value)
        {
            if (value == null) return TestOutcome.Inconclusive;
            if (value.StartsWith("Passed", StringComparison.Ordinal)) return TestOutcome.Passed;
            if (value.StartsWith("Failed", StringComparison.Ordinal)) return TestOutcome.Failed;
            if (value.StartsWith("Skipped", StringComparison.Ordinal)) return TestOutcome.Skipped;
            return TestOutcome.Inconclusive;
        }

        private static double ToDouble(string value)
        {
            double parsed;
            return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed) ? parsed : 0;
        }
    }
}
