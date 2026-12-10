using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Testing.Shared.Generator.Cli;

namespace Testing.Shared.Generator.Tests
{
    /// <summary>후보 선택: 결과 XML 점수(쌍둥이 판정 포함)와 요구사항별 선택 규칙.</summary>
    [TestFixture]
    public class SelectTests
    {
        static string Xml(params (string cls, string name, string result, string tc)[] cases) =>
            "<test-run>" + string.Concat(cases.Select(c =>
                $"<test-case classname=\"Gen.{c.cls}\" name=\"{c.name}\" result=\"{c.result}\"><properties><property name=\"Tc\" value=\"{c.tc}\" /></properties></test-case>")) + "</test-run>";

        [Test]
        public void 통과했고_쌍둥이가_실패하면_의미_있는_통과_쌍둥이도_통과하면_약한_시험이다()
        {
            var s = CandidateSelector.Score(Xml(
                ("GeneratedTests_local", "A", "Passed", "GEN-FR-X-001-01"),
                ("GeneratedTests_local_NoAct", "A_NoAct", "Failed", "GEN-FR-X-001-01"),
                ("GeneratedTests_local", "B", "Passed", "GEN-FR-X-001-02"),
                ("GeneratedTests_local_NoAct", "B_NoAct", "Passed", "GEN-FR-X-001-02"),
                ("GeneratedTests_local", "C", "Failed", "GEN-FR-X-002-01")));
            Assert.That(s["FR-X-001"].Tests, Is.EqualTo(2));
            Assert.That(s["FR-X-001"].Good, Is.EqualTo(1));
            Assert.That(s["FR-X-001"].Weak, Is.EqualTo(1));
            Assert.That(s["FR-X-002"].Good, Is.EqualTo(0));
        }

        [Test]
        public void 의미_있는_통과가_많은_후보_같으면_약한_시험이_적은_후보_같으면_앞_후보를_고르고_계획_없는_후보는_뺀다()
        {
            var a = new Dictionary<string, CandidateScore> { ["R1"] = new CandidateScore { Good = 1, Weak = 1 }, ["R2"] = new CandidateScore { Good = 1 }, ["R3"] = new CandidateScore() };
            var b = new Dictionary<string, CandidateScore> { ["R1"] = new CandidateScore { Good = 1, Weak = 0 }, ["R2"] = new CandidateScore { Good = 1 }, ["R4"] = new CandidateScore { Good = 2 } };
            var planned = new List<ISet<string>> { new HashSet<string> { "R1", "R2", "R3" }, new HashSet<string> { "R1", "R2", "R4" } };
            var choice = CandidateSelector.Choose(new[] { a, b }, planned);
            Assert.That(choice["R1"], Is.EqualTo(1));
            Assert.That(choice["R2"], Is.EqualTo(0));
            Assert.That(choice["R3"], Is.EqualTo(0));
            Assert.That(choice["R4"], Is.EqualTo(1));
        }
    }
}
