using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Testing.Shared.Generator;

namespace Testing.Shared.Generator.Tests
{
    /// <summary>작은 로컬 모델용 보조 장치: 근거 번호, 응답 정리, TC 단위 2단계, JSON 스키마.</summary>
    [TestFixture]
    public class StructuredTests
    {
        static RequirementInput Req => Fx.Requirement("FR-FRESH-001");

        [Test]
        public void 근거_번호로_고른_문구는_본문_한_줄이라_기존_근거_검증을_통과한다()
        {
            var ev = EvidenceList.From(Req.Stage1Corpus);
            Assert.That(ev.Units.Count, Is.GreaterThan(10));

            var design = (Dictionary<string, object>)Json.Parse(
                "{\"requirementId\":\"FR-FRESH-001-000\",\"testCases\":[{\"title\":\"t\",\"technique\":\"명세 기반\",\"priority\":\"High\"," +
                "\"precondition\":\"p\",\"steps\":[\"s\"],\"testData\":\"d\",\"expected\":\"e\",\"evidence\":{\"ref\":\"E3\"}}]}");
            var pre = new ValidationResult();
            ResponseNormalizer.SetRequirementId(design, "FR-FRESH-001");
            ResponseNormalizer.ResolveEvidenceRefs(design, ev, pre);

            Assert.That(pre.IsValid, Is.True);
            var vr = TcDesignValidator.Validate(design, "FR-FRESH-001", Req.Stage1Corpus, out var parsed);
            Assert.That(vr.IsValid, Is.True, vr.ToFeedback());
            Assert.That(parsed.TestCases[0].EvidenceQuote, Is.EqualTo(ev.Units[2]));
        }

        [Test]
        public void 목록에_없는_근거_번호는_검증_실패로_돌아간다()
        {
            var ev = EvidenceList.From(Req.Stage1Corpus);
            var design = Json.Parse("{\"requirementId\":\"FR-FRESH-001\",\"testCases\":[{\"evidence\":{\"ref\":\"E9999\"}}]}");
            var pre = new ValidationResult();
            ResponseNormalizer.ResolveEvidenceRefs(design, ev, pre);
            Assert.That(pre.IsValid, Is.False);
            Assert.That(pre.ToFeedback(), Does.Contain("근거 목록에 없는 번호"));
        }

        [Test]
        public void 표의_줄은_구분선을_유지해_보여_주고_문구에서는_뺀다()
        {
            var ev = EvidenceList.From("| 재료 | 손질 |\n|---|---|\n| 빵 | ✗ |");
            Assert.That(ev.Units, Is.EqualTo(new[] { "재료 손질", "빵 ✗" }));
            Assert.That(ev.PromptText(), Does.Contain("[E2] | 빵 | ✗ |"));
        }

        [Test]
        public void 단건_프롬프트는_자리표시자_대신_실제_요구사항_ID_를_보여_준다()
        {
            var p1 = PromptBuilder.BuildStage1(Req, null);
            var p2 = PromptBuilder.BuildStage2(Req, "{}", "목록", null);
            Assert.That(p1.System + p1.User + p2.User, Does.Not.Contain("FR-XXX-000"));
            Assert.That(p1.System, Does.Contain("\"requirementId\": \"FR-FRESH-001\""));
        }

        [Test]
        public void 근거_자동_모드의_2단계_프롬프트에는_복사할_근거_자리표시자가_없다()
        {
            var p = PromptBuilder.BuildStage2(Req, "{}", "목록", null, true);
            Assert.That(p.User, Does.Not.Contain("(본문에서 복사한 문구)"));
            Assert.That(p.User, Does.Not.Contain("\"evidence\":\"근거\""));
            var c = PromptBuilder.BuildStage2Case(Req, "{}", 1, "제목", "목록", null, true);
            Assert.That(c.User, Does.Contain("\"case\": {"));
            Assert.That(c.User, Does.Contain("testCases[1] 하나만"));
        }

        [Test]
        public void 생략한_expect_근거는_case_가_가리키는_TC_설계의_근거로_채운다()
        {
            var plan = Json.Parse("{\"cases\":[{\"designIndex\":1,\"steps\":[{\"op\":\"expect\"},{\"op\":\"assume\"},{\"op\":\"expect\",\"evidence\":\"원래\"}]}]}");
            ResponseNormalizer.FillExpectEvidence(plan, new List<string> { "근거0", "근거1" });
            var steps = (List<object>)((Dictionary<string, object>)((List<object>)((Dictionary<string, object>)plan)["cases"])[0])["steps"];
            Assert.That(((Dictionary<string, object>)steps[0])["evidence"], Is.EqualTo("근거1"));
            Assert.That(((Dictionary<string, object>)steps[1]).ContainsKey("evidence"), Is.False);
            Assert.That(((Dictionary<string, object>)steps[2])["evidence"], Is.EqualTo("원래"));
        }

        [Test]
        public void TC_단위_응답은_일반_실행_계획_모양으로_감싼다()
        {
            var issues = new ValidationResult();
            var a = ResponseNormalizer.WrapSingleCase(Json.Parse("{\"reasoning\":\"r\",\"case\":{\"name\":\"Abc\",\"designIndex\":5}}"), "FR-X-001", 2, issues);
            Assert.That(issues.IsValid, Is.True);
            Assert.That(((Dictionary<string, object>)((List<object>)a["cases"])[0])["designIndex"], Is.EqualTo(2.0));

            var b = ResponseNormalizer.WrapSingleCase(Json.Parse("{\"unconvertible\":\"카탈로그에 없는 기능이다\"}"), "FR-X-001", 0, issues);
            Assert.That(((List<object>)b["unconvertible"]).Count, Is.EqualTo(1));

            ResponseNormalizer.WrapSingleCase(Json.Parse("{\"cases\":[]}"), "FR-X-001", 0, issues);
            Assert.That(issues.IsValid, Is.False);
        }

        [Test]
        public void 스키마는_올바른_JSON_이고_이름은_이번_카탈로그로_한정한다()
        {
            var classes = new List<string> { "IngredientItem", "Carryable", "IngredientDefinition" };
            var s1 = Schemas.Stage1("FR-FRESH-001", EvidenceList.From(Req.Stage1Corpus));
            var s2 = Schemas.Stage2("FR-FRESH-001", 2, Fx.Catalog, classes, true);
            var s3 = Schemas.Stage2Case(Fx.Catalog, classes, true, 1, true);
            foreach (var s in new[] { s1, s2, s3 }) Assert.DoesNotThrow(() => Json.Parse(s));

            Assert.That(s1, Does.Contain("\"E1\""));
            Assert.That(s2, Does.Contain("\"IngredientItem\""));
            Assert.That(s2, Does.Not.Contain("\"Vector3\""));
            Assert.That(s2, Does.Contain("\"Update\""));             // 비공개 메서드는 invokePrivate 목록에
            Assert.That(s3, Does.Contain("\"reasoning\""));
        }
    }
}
