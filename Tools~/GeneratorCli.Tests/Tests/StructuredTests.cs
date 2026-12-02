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
        [Test]
        public void 앞에서_만든_객체_변수_이름을_문자열로_쓰면_ref_로_바꾼다()
        {
            var plan = Json.Parse("{\"cases\":[{\"steps\":[{\"op\":\"create\",\"as\":\"def\"},{\"op\":\"call\",\"args\":[\"def\",\"text\"]},{\"op\":\"call\",\"args\":[\"later\"]},{\"op\":\"create\",\"as\":\"later\"}]}]}");
            ResponseNormalizer.FixVariableStrings(plan);
            var text = Json.ReSerialize(plan);
            Assert.That(text, Does.Contain("[{\"ref\":\"def\"},\"text\"]"));
            Assert.That(text, Does.Contain("[\"later\"]"));     // 만들기 전의 이름은 바꾸지 않는다
        }
        [Test]
        public void 같은_이름으로_다시_받은_호출_결과는_다음_번호로_바꾸고_뒤의_참조도_고친다()
        {
            var plan = Json.Parse("{\"cases\":[{\"steps\":[{\"op\":\"call\",\"as\":\"result\"},{\"op\":\"expect\",\"actual\":{\"target\":\"result\"}},"
                + "{\"op\":\"call\",\"as\":\"result\"},{\"op\":\"expect\",\"actual\":{\"target\":\"result\"}}]}]}");
            ResponseNormalizer.RenameShadowedResults(plan);
            var text = Json.ReSerialize(plan);
            Assert.That(text, Is.EqualTo("{\"cases\":[{\"steps\":[{\"op\":\"call\",\"as\":\"result\"},{\"op\":\"expect\",\"actual\":{\"target\":\"result\"}},"
                + "{\"op\":\"call\",\"as\":\"result2\"},{\"op\":\"expect\",\"actual\":{\"target\":\"result2\"}}]}]}"));
        }
        [Test]
        public void 적은_패턴에_필요한_단계가_없으면_실제_단계에_맞는_패턴으로_바꾼다()
        {
            var plan = Json.Parse("{\"cases\":[{\"pattern\":\"P1\",\"steps\":[{\"op\":\"invokePrivate\"},{\"op\":\"expect\"}]},{\"pattern\":\"P2\",\"steps\":[{\"op\":\"setField\"}]}]}");
            ResponseNormalizer.FixPatterns(plan);
            Assert.That(Json.ReSerialize(plan), Does.Contain("\"pattern\":\"P3\"").And.Contain("\"pattern\":\"P2\""));
        }

        [Test]
        public void 스키마는_변수_이름을_클래스에_묶고_비공개_호출을_진입점으로_한정한다()
        {
            var classes = new List<string> { "IngredientItem", "Carryable", "IngredientDefinition" };
            var s = Schemas.Stage2Case(Fx.Catalog, classes, true, 0, false, true, false, new[] { "IngredientItem.Update" });
            Assert.That(s, Does.Contain("^(ingredientItem)[2-3]?$"));
            Assert.That(s, Does.Not.Contain("\"measureDt\""));      // dt 를 쓰지 않는 분류
            var all = Schemas.Stage2Case(Fx.Catalog, classes, true, 0);
            Assert.That(all, Does.Contain("\"measureDt\""));
        }
        [Test]
        public void 사칙연산_식은_검증기가_계산해_숫자로_쓴다()
        {
            Assert.That(Arith.TryEval("0.5 / 1.9", out var a), Is.True);
            Assert.That(a, Is.EqualTo(0.5 / 1.9).Within(1e-12));
            Assert.That(Arith.TryEval("-(2 + 3) * 0.45", out var b), Is.True);
            Assert.That(b, Is.EqualTo(-2.25).Within(1e-12));
            Assert.That(Arith.TryEval("2 +", out _), Is.False);
            Assert.That(Arith.TryEval("(1", out _), Is.False);
        }
        [Test]
        public void 만들지_않은_객체_변수는_처음_쓰는_단계_앞에_create_를_넣는다()
        {
            var plan = Json.Parse("{\"cases\":[{\"steps\":[{\"op\":\"setField\",\"target\":\"ingredientItem\"},{\"op\":\"call\",\"target\":\"ingredientItem\",\"args\":[{\"ref\":\"ingredientDefinition\"}]},{\"op\":\"call\",\"target\":\"unknownThing\"}]}]}");
            ResponseNormalizer.DeclareMissingObjects(plan, Fx.Catalog, new[] { "IngredientItem", "IngredientDefinition" });
            var text = Json.ReSerialize(plan);
            Assert.That(text, Does.StartWith("{\"cases\":[{\"steps\":[{\"op\":\"create\",\"as\":\"ingredientItem\",\"type\":\"IngredientItem\"},{\"op\":\"setField\""));
            Assert.That(text, Does.Contain("{\"op\":\"create\",\"as\":\"ingredientDefinition\",\"type\":\"IngredientDefinition\"},{\"op\":\"call\""));
            Assert.That(text, Does.Not.Contain("\"as\":\"unknownThing\""));
        }
        [Test]
        public void 카탈로그_생성_방법의_초기화가_빠지면_정의를_만들어_Initialize_를_넣는다()
        {
            var plan = Json.Parse("{\"cases\":[{\"steps\":[{\"op\":\"create\",\"as\":\"ingredientItem\",\"type\":\"IngredientItem\"},{\"op\":\"expect\"}]}]}");
            ResponseNormalizer.EnsureInitCalls(plan, Fx.Catalog, new[] { "IngredientItem", "IngredientDefinition" });
            Assert.That(Json.ReSerialize(plan), Is.EqualTo("{\"cases\":[{\"steps\":[{\"op\":\"create\",\"as\":\"ingredientDefinition\",\"type\":\"IngredientDefinition\"},"
                + "{\"op\":\"create\",\"as\":\"ingredientItem\",\"type\":\"IngredientItem\"},{\"op\":\"call\",\"target\":\"ingredientItem\",\"method\":\"Initialize\",\"args\":[{\"ref\":\"ingredientDefinition\"}]},{\"op\":\"expect\"}]}]}"));
        }
        [Test]
        public void 실패한_dt_감소_기대는_실패_메시지로_고정과_다시_채움을_구분해_알려_준다()
        {
            var fixedCase = (Dictionary<string, object>)Json.Parse("{\"steps\":[{\"op\":\"expect\",\"expectedMinus\":{\"value\":0,\"dt\":\"dt\"}}]}");
            Assert.That(GenerationPipeline.DtHint(fixedCase, "Expected: -0.0668815374f +/- 0.001 But was: 0.0f"), Does.Contain("expected 를 0 으로"));
            var refill = (Dictionary<string, object>)Json.Parse("{\"steps\":[{\"op\":\"expect\",\"expectedMinus\":{\"value\":-1,\"dt\":\"dt\"}}]}");
            Assert.That(GenerationPipeline.DtHint(refill, "Expected: -1.06688154f +/- 0.001 But was: 19.9331188f"), Does.Contain("value 를 20 으로"));
            Assert.That(GenerationPipeline.DtHint(refill, "Expected: 3 But was: 4"), Does.Contain("이유를 찾아"));
        }
        [Test]
        public void 결과를_받지_않은_Try_준비_호출은_assume_으로_성공을_확인한다()
        {
            var plan = Json.Parse("{\"cases\":[{\"steps\":[{\"op\":\"create\",\"as\":\"cuttingStation\",\"type\":\"CuttingStation\"},"
                + "{\"op\":\"call\",\"target\":\"cuttingStation\",\"method\":\"TryPlace\",\"args\":[{\"ref\":\"ingredientItem\"}]},"
                + "{\"op\":\"call\",\"target\":\"cuttingStation\",\"method\":\"OnWorkHeld\",\"args\":[1]},{\"op\":\"expect\"}]}]}");
            ResponseNormalizer.AssumeTryCalls(plan, Fx.Catalog);
            var text = Json.ReSerialize(plan);
            Assert.That(text, Does.Contain("\"method\":\"TryPlace\",\"args\":[{\"ref\":\"ingredientItem\"}],\"as\":\"result\"},{\"op\":\"assume\",\"actual\":{\"target\":\"result\"},\"is\":\"true\""));
            Assert.That(text, Does.Contain("cuttingStation.TryPlace(ingredientItem)"));
        }
        [Test]
        public void 숫자로_적은_dt_기대도_실제_값이_정수보다_조금_작으면_다시_채움으로_해석한다()
        {
            var lit = (Dictionary<string, object>)Json.Parse("{\"steps\":[{\"op\":\"measureDt\",\"as\":\"dt\"},{\"op\":\"expect\",\"expected\":-1.06688154}]}");
            Assert.That(GenerationPipeline.DtHint(lit, "Expected: -1.06688154f +/- 0.001 But was: 19.9331188f"), Does.Contain("value 를 20 으로"));
        }
        [Test]
        public void assume_로_참이길_바라는_호출이_읽는_필드를_정하지_않으면_알린다()
        {
            var w = (Dictionary<string, object>)Json.Parse("{\"cases\":[{\"steps\":[{\"op\":\"create\",\"as\":\"ingredientDefinition\",\"type\":\"IngredientDefinition\"},"
                + "{\"op\":\"call\",\"target\":\"ingredientDefinition\",\"method\":\"CanChop\",\"args\":[{\"enum\":\"ProcessState\",\"name\":\"Raw\"}],\"as\":\"result\"},"
                + "{\"op\":\"assume\",\"actual\":{\"target\":\"result\"},\"is\":\"true\"}]}]}");
            var issues = new ValidationResult();
            GenerationPipeline.CheckAssumeFields(w, Fx.Catalog, issues);
            Assert.That(issues.ToFeedback(), Does.Contain("fields 로 Choppable"));
            var ok = (Dictionary<string, object>)Json.Parse(Json.ReSerialize(w).Replace("\"type\":\"IngredientDefinition\"}", "\"type\":\"IngredientDefinition\",\"fields\":{\"Choppable\":true}}"));
            var issues2 = new ValidationResult();
            GenerationPipeline.CheckAssumeFields(ok, Fx.Catalog, issues2);
            Assert.That(issues2.IsValid, Is.True);
        }
        [Test]
        public void repair_실제_값이_인자와_카탈로그_기본값의_나눗셈이면_식을_알려_준다()
        {
            var prev = (Dictionary<string, object>)Json.Parse("{\"steps\":[{\"op\":\"create\",\"as\":\"ingredientDefinition\",\"type\":\"IngredientDefinition\",\"fields\":{\"Choppable\":true}},"
                + "{\"op\":\"create\",\"as\":\"cuttingStation\",\"type\":\"CuttingStation\"},{\"op\":\"call\",\"target\":\"cuttingStation\",\"method\":\"OnWorkHeld\",\"args\":[1.9]}]}");
            var hint = GenerationPipeline.RatioHint(prev, "Expected: 1 But was: 0.75999999f", Fx.Catalog);
            Assert.That(hint, Does.Contain("1.9 / 2.5"));
        }
        [Test]
        public void 실행에서_틀린_기대값을_다시_쓰면_알리고_준비_확인_실패는_제외한다()
        {
            var w = (Dictionary<string, object>)Json.Parse("{\"cases\":[{\"steps\":[{\"op\":\"expect\",\"is\":\"approx\",\"expected\":0.45}]}]}");
            Assert.That(GenerationPipeline.RepeatsFailedValue(w, "Expected: 0.449999988f +/- 0.001 But was: 0.202499986f", out var e), Is.True);
            Assert.That(e, Is.EqualTo("0.449999988"));
            Assert.That(GenerationPipeline.RepeatsFailedValue(w, "준비 단계 확인 실패: x Expected: 0.45 But was: 0.2", out _), Is.False);
            Assert.That(GenerationPipeline.RepeatsFailedValue(w, "Expected: 0.9 But was: 0.2", out _), Is.False);
        }
        [Test]
        public void repair_실제_값이_vec3_성분과_메서드_설명의_계수의_곱이면_식을_알려_준다()
        {
            var prev = (Dictionary<string, object>)Json.Parse("{\"steps\":[{\"op\":\"invokePrivate\",\"static\":true,\"type\":\"ThrownItem\",\"method\":\"WeightedDistance\",\"args\":[{\"vec3\":[0,0.45,0]},{\"vec3\":[0,0,0]}],\"as\":\"result\"}]}");
            var hint = GenerationPipeline.RatioHint(prev, "Expected: 0.449999988f But was: 0.202499986f", Fx.Catalog);
            Assert.That(hint, Does.Contain("0.45 * 0.45"));
        }
        [Test]
        public void 준비_확인_앞의_단계가_실패한_case_와_같으면_같다고_본다()
        {
            var prev = (Dictionary<string, object>)Json.Parse("{\"steps\":[{\"op\":\"call\",\"target\":\"a\",\"method\":\"TryM\",\"as\":\"r\"},{\"op\":\"assume\",\"is\":\"true\"},{\"op\":\"expect\",\"is\":\"equal\",\"expected\":1}]}");
            var sameSetup = (Dictionary<string, object>)Json.Parse("{\"cases\":[{\"steps\":[{\"op\":\"call\",\"target\":\"a\",\"method\":\"TryM\",\"as\":\"r\"},{\"op\":\"assume\",\"is\":\"true\"},{\"op\":\"expect\",\"is\":\"equal\",\"expected\":0.9}]}]}");
            var newSetup = (Dictionary<string, object>)Json.Parse("{\"cases\":[{\"steps\":[{\"op\":\"create\",\"as\":\"b\",\"type\":\"B\"},{\"op\":\"call\",\"target\":\"a\",\"method\":\"TryM\",\"as\":\"r\"},{\"op\":\"assume\",\"is\":\"true\"}]}]}");
            Assert.That(GenerationPipeline.SameSetup(sameSetup, prev), Is.True);
            Assert.That(GenerationPipeline.SameSetup(newSetup, prev), Is.False);
            var reordered = (Dictionary<string, object>)Json.Parse("{\"cases\":[{\"steps\":[{\"op\":\"call\",\"target\":\"a\",\"method\":\"TryM\",\"as\":\"r\"},{\"op\":\"assume\",\"is\":\"true\"},{\"op\":\"call\",\"target\":\"a\",\"method\":\"Other\"}]}]}");
            Assert.That(GenerationPipeline.SameSetup(reordered, prev), Is.True);
        }
        [Test]
        public void 틀린_참거짓_기대를_is_로_다시_써도_알린다()
        {
            var w = (Dictionary<string, object>)Json.Parse("{\"cases\":[{\"steps\":[{\"op\":\"expect\",\"actual\":{\"target\":\"h\",\"member\":\"IsEmpty\"},\"is\":\"true\"}]}]}");
            Assert.That(GenerationPipeline.RepeatsFailedValue(w, "근거: x Expected: True But was: False", out _), Is.True);
            Assert.That(GenerationPipeline.RepeatsFailedValue(w, "근거: x Expected: False But was: True", out _), Is.False);
        }
        [Test]
        public void 틀린_기대값을_식으로_다시_써도_알린다()
        {
            var w = (Dictionary<string, object>)Json.Parse("{\"cases\":[{\"steps\":[{\"op\":\"expect\",\"is\":\"approx\",\"expected\":{\"expr\":\"1.5 / 1.5 * 0.5\"}}]}]}");
            Assert.That(GenerationPipeline.RepeatsFailedValue(w, "Expected: 0.5f +/- 0.00999999978f But was: -1.0f", out _), Is.True);
        }
        [Test]
        public void 실패한_case_와_근거만_다르고_단계가_같으면_같다고_본다()
        {
            var prev = (Dictionary<string, object>)Json.Parse("{\"steps\":[{\"op\":\"call\",\"target\":\"a\",\"method\":\"M\"},{\"op\":\"expect\",\"is\":\"true\",\"evidence\":\"x\"}]}");
            var same = (Dictionary<string, object>)Json.Parse("{\"cases\":[{\"steps\":[{\"method\":\"M\",\"op\":\"call\",\"target\":\"a\"},{\"op\":\"expect\",\"is\":\"true\",\"evidence\":\"y\"}]}]}");
            var diff = (Dictionary<string, object>)Json.Parse("{\"cases\":[{\"steps\":[{\"op\":\"call\",\"target\":\"a\",\"method\":\"N\"},{\"op\":\"expect\",\"is\":\"true\"}]}]}");
            Assert.That(GenerationPipeline.SameSteps(same, prev), Is.True);
            Assert.That(GenerationPipeline.SameSteps(diff, prev), Is.False);
        }

        [Test]
        public void 같은_변수를_같은_형식으로_다시_만들면_뒤의_create_를_지우고_fields_를_합친다()
        {
            var w = (Dictionary<string, object>)Json.Parse(@"{""cases"":[{""steps"":[
                {""op"":""create"",""as"":""cuttingStation"",""type"":""CuttingStation""},
                {""op"":""create"",""as"":""def"",""type"":""IngredientDefinition""},
                {""op"":""create"",""as"":""def"",""type"":""IngredientDefinition"",""fields"":{""Choppable"":true}},
                {""op"":""create"",""as"":""cuttingStation"",""type"":""CuttingStation""},
                {""op"":""create"",""as"":""x"",""type"":""A""},
                {""op"":""create"",""as"":""x"",""type"":""B""}]}]}");
            ResponseNormalizer.DropDuplicateCreates(w);
            var steps = (List<object>)((Dictionary<string, object>)((List<object>)w["cases"])[0])["steps"];
            Assert.That(steps.Count, Is.EqualTo(4));
            var def = (Dictionary<string, object>)steps[1];
            Assert.That(((Dictionary<string, object>)def["fields"])["Choppable"], Is.EqualTo(true));
        }

        [Test]
        public void 결과를_안_받은_호출_뒤의_정의되지_않은_result_는_그_호출에_묶고_인자_없는_메서드의_인자는_지운다()
        {
            var w = (Dictionary<string, object>)Json.Parse(@"{""cases"":[{""steps"":[
                {""op"":""create"",""as"":""def"",""type"":""IngredientDefinition""},
                {""op"":""create"",""as"":""t"",""type"":""ThrownItem""},
                {""op"":""call"",""target"":""def"",""method"":""CanCook"",""args"":[{""enum"":""ProcessState"",""name"":""Raw""}]},
                {""op"":""invokePrivate"",""target"":""t"",""method"":""Update"",""args"":[1]},
                {""op"":""assume"",""actual"":{""target"":""result2""},""is"":""true""}]}]}");
            ResponseNormalizer.BindResultsAndDropExtraArgs(w, Fx.Catalog);
            var steps = ((List<object>)((Dictionary<string, object>)((List<object>)w["cases"])[0])["steps"]).Cast<Dictionary<string, object>>().ToList();
            Assert.That(steps[2]["as"], Is.EqualTo("result2"), "Update 는 void 라 건너뛰고 CanCook 에 묶는다");
            Assert.That(steps[3].ContainsKey("as"), Is.False);
            Assert.That((List<object>)steps[3]["args"], Is.Empty);
        }

        [Test]
        public void 객체_자리에_넣은_열거형_값은_그_형식_객체를_만들어_넣는다()
        {
            var w = (Dictionary<string, object>)Json.Parse(@"{""cases"":[{""steps"":[
                {""op"":""create"",""as"":""plateItem"",""type"":""PlateItem""},
                {""op"":""create"",""as"":""thrownItem"",""type"":""ThrownItem""},
                {""op"":""call"",""target"":""plateItem"",""method"":""TryAdd"",""args"":[{""enum"":""IngredientType"",""name"":""Tomato""}]},
                {""op"":""setField"",""target"":""thrownItem"",""field"":""_item"",""value"":{""enum"":""IngredientType"",""name"":""Cheese""}}]}]}");
            ResponseNormalizer.EnumArgsToObjects(w, Fx.Catalog);
            var steps = ((List<object>)((Dictionary<string, object>)((List<object>)w["cases"])[0])["steps"]).Cast<Dictionary<string, object>>().ToList();
            Assert.That(steps[2]["op"], Is.EqualTo("create"));
            Assert.That(steps[2]["type"], Is.EqualTo("IngredientItem"));
            Assert.That(Json.ReSerialize(steps[3]["args"]), Does.Contain("\"ref\":\"ingredientItem\""));
            Assert.That(Json.ReSerialize(steps[4]["value"]), Does.Contain("\"ref\":\"ingredientItem\""), "이미 만든 IngredientItem 을 다시 쓴다");
            Assert.That(steps.Count, Is.EqualTo(5));
        }

        [Test]
        public void 다른_형식_객체를_객체_자리에_넣으면_맞는_형식_객체로_바꾼다()
        {
            var w = (Dictionary<string, object>)Json.Parse(@"{""cases"":[{""steps"":[
                {""op"":""create"",""as"":""thrownItem"",""type"":""ThrownItem""},
                {""op"":""setField"",""target"":""thrownItem"",""field"":""_item"",""value"":{""ref"":""thrownItem""}}]}]}");
            var made = ResponseNormalizer.EnumArgsToObjects(w, Fx.Catalog);
            var steps = ((List<object>)((Dictionary<string, object>)((List<object>)w["cases"])[0])["steps"]).Cast<Dictionary<string, object>>().ToList();
            Assert.That(made, Does.Contain("IngredientItem").And.Contain("IngredientDefinition"));
            Assert.That(steps[1]["op"], Is.EqualTo("create"));
            Assert.That(Json.ReSerialize(steps[2]["value"]), Does.Not.Contain("\"thrownItem\""));
        }
    }
}
