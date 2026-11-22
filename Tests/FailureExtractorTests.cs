using System.Linq;
using NUnit.Framework;
using Testing.Shared.Triage;

namespace Testing.Shared.Triage.Tests
{
    /// <summary>NUnit 결과 XML 에서 실패 입력 묶음을 뽑는 변환기 시험. 시험 이름과 ID 는 가상의 값이다.</summary>
    [TestFixture]
    public class FailureExtractorTests
    {
        const string Xml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<test-run id=""2"" testcasecount=""5"" result=""Failed"" total=""5"" passed=""2"" failed=""2"" skipped=""1"">
  <test-suite type=""Assembly"" name=""Demo.Tests.dll"" fullname=""Demo.Tests.dll"">
    <properties><property name=""Category"" value=""EditMode"" /></properties>
    <test-suite type=""TestFixture"" name=""DialTests"" fullname=""Demo.DialTests"">
      <properties><property name=""Category"" value=""FR_DIAL_001"" /></properties>
      <test-case name=""Spin_AddsOne"" fullname=""Demo.DialTests.Spin_AddsOne"" result=""Failed"" duration=""0.02"">
        <properties><property name=""TC"" value=""DIAL-001"" /></properties>
        <failure>
          <message><![CDATA[  Expected: 3
  But was:  0]]></message>
          <stack-trace><![CDATA[at Demo.DialTests.Spin_AddsOne () in DialTests.cs:line 21]]></stack-trace>
        </failure>
        <output><![CDATA[Dial spun]]></output>
      </test-case>
      <test-case name=""Spin_Twice"" fullname=""Demo.DialTests.Spin_Twice"" result=""Failed:Error"" duration=""0.01"">
        <properties><property name=""TC"" value=""DIAL-002"" /></properties>
        <failure><message>NullReferenceException</message></failure>
      </test-case>
      <test-case name=""Reset_Works"" fullname=""Demo.DialTests.Reset_Works"" result=""Passed"" duration=""0.01"" />
      <test-case name=""Reset_Twice"" fullname=""Demo.DialTests.Reset_Twice"" result=""Passed"" duration=""0.01"" />
      <test-case name=""Ignored_One"" fullname=""Demo.DialTests.Ignored_One"" result=""Skipped"" duration=""0"" />
    </test-suite>
  </test-suite>
</test-run>";

        [Test]
        public void 실패한_시험만_뽑고_통과와_건너뜀은_개수만_센다()
        {
            var e = FailureExtractor.Extract(Xml);
            Assert.That(e.Total, Is.EqualTo(5));
            Assert.That(e.Passed, Is.EqualTo(2));
            Assert.That(e.Skipped, Is.EqualTo(1));
            Assert.That(e.Failures.Count, Is.EqualTo(2));
        }

        [Test]
        public void 시험_정보를_채우고_요구사항_ID_를_되돌린다()
        {
            var f = FailureExtractor.Extract(Xml).Failures[0];
            Assert.That(f.FullName, Is.EqualTo("Demo.DialTests.Spin_AddsOne"));
            Assert.That(f.Assembly, Is.EqualTo("Demo.Tests.dll"));
            Assert.That(f.Tc, Is.EqualTo("DIAL-001"));
            Assert.That(f.Categories, Does.Contain("EditMode"));
            Assert.That(f.RequirementIds, Is.EquivalentTo(new[] { "FR-DIAL-001" }));
            Assert.That(f.Message, Does.Contain("Expected: 3"));
            Assert.That(f.StackTrace, Does.Contain("DialTests.cs:line 21"));
            Assert.That(f.Output, Is.EqualTo("Dial spun"));
        }

        [Test]
        public void 알려진_결함은_분류_대상에서_빼고_따로_모은다()
        {
            var e = FailureExtractor.Extract(Xml, new[] { "dial-002" });
            Assert.That(e.Failures.Count, Is.EqualTo(1));
            Assert.That(e.KnownDefects.Count, Is.EqualTo(1));
            Assert.That(e.KnownDefects[0].Tc, Is.EqualTo("DIAL-002"));

            var byName = FailureExtractor.Extract(Xml, new[] { "Demo.DialTests.Spin_AddsOne" });
            Assert.That(byName.KnownDefects[0].Name, Is.EqualTo("Spin_AddsOne"));
        }

        [Test]
        public void 너무_긴_필드는_잘라_표시한다()
        {
            var big = new string('x', FailureExtractor.MaxFieldLength + 50);
            var xml = Xml.Replace("NullReferenceException", big);
            var f = FailureExtractor.Extract(xml).Failures[1];
            Assert.That(f.Truncated, Is.True);
            Assert.That(f.Message, Does.Contain("(이하 생략)"));
            Assert.That(f.Message.Length < big.Length, Is.True);
        }

        [Test]
        public void 본문에_고정_머리말과_내용이_들어_있다()
        {
            var corpus = FailureExtractor.Extract(Xml).Failures[0].Corpus;
            Assert.That(corpus, Does.Contain("[시험] Demo.DialTests.Spin_AddsOne"));
            Assert.That(corpus, Does.Contain("[TC] DIAL-001"));
            Assert.That(corpus, Does.Contain("[실패 메시지]"));
            Assert.That(corpus, Does.Contain("[스택]"));
            Assert.That(corpus, Does.Contain("[출력]"));
            var noStack = FailureExtractor.Extract(Xml).Failures[1].Corpus;
            Assert.That(noStack, Does.Not.Contain("[스택]"));
        }

        [Test]
        public void 만든_컨텍스트로_분류_JSON_을_검증할_수_있다()
        {
            var f = FailureExtractor.Extract(Xml).Failures[0];
            var json = "{ \"testName\": \"Demo.DialTests.Spin_AddsOne\", \"requirementIds\": [\"FR-DIAL-001\"], \"category\": \"defect\", \"confidence\": \"high\"," +
                       " \"summary\": \"Spin 호출 뒤 값이 갱신되지 않음\", \"evidence\": [\"But was: 0\"], \"suspectedCause\": \"추정: Spin 이 값을 갱신하지 않음\"," +
                       " \"duplicateOf\": [], \"action\": \"skip\" }";
            var r = TriageValidator.Validate(Json.Parse(json), f.ToContext(), out var t);
            Assert.That(r.IsValid, Is.True, r.ToFeedback());
            Assert.That(t.Category, Is.EqualTo("defect"));
        }

        [Test]
        public void 형식이_잘못된_입력은_예외로_알린다()
        {
            Assert.Throws<TriageInputException>(() => FailureExtractor.Extract(""));
            Assert.Throws<TriageInputException>(() => FailureExtractor.Extract("<a>"));
            Assert.Throws<TriageInputException>(() => FailureExtractor.Extract("<root/>"));
        }
    }
}
