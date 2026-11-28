using System.Collections.Generic;
using NUnit.Framework;
using Testing.Shared.Generator;

namespace Testing.Shared.Generator.Tests
{
    /// <summary>
    /// create 의 on, awake, assume 단계 시험. 프로젝트와 무관한 가상의 클래스(Lamp, Bulb 등)로 만든 작은 카탈로그를 쓴다.
    /// </summary>
    [TestFixture]
    public class LifecycleVocabularyTests
    {
        // Lamp: Awake 가 있고 Bulb 를 요구한다. Bulb: 수명주기 없음을 밝힌 클래스. Sensor: 수명주기를 밝히지 않은 클래스. Preset: 데이터 객체.
        const string CatalogJson = @"{ ""classes"": [
  { ""class"": ""Lamp"", ""namespace"": ""Demo.Core"", ""kind"": ""component"", ""baseClass"": ""MonoBehaviour"",
    ""requires"": [""Bulb""], ""lifecycle"": [""Awake""],
    ""members"": [
      { ""name"": ""Brightness"", ""memberKind"": ""property"", ""signature"": ""int"", ""visibility"": ""public"" },
      { ""name"": ""TurnOn"", ""memberKind"": ""method"", ""signature"": ""bool TurnOn(int level)"", ""visibility"": ""public"" } ] },
  { ""class"": ""Bulb"", ""namespace"": ""Demo.Core"", ""kind"": ""component"", ""baseClass"": ""MonoBehaviour"", ""lifecycle"": [] },
  { ""class"": ""Sensor"", ""namespace"": ""Demo.Core"", ""kind"": ""component"", ""baseClass"": ""MonoBehaviour"" },
  { ""class"": ""Preset"", ""namespace"": ""Demo.Data"", ""kind"": ""scriptable"", ""baseClass"": ""ScriptableObject"",
    ""members"": [ { ""name"": ""Level"", ""memberKind"": ""field"", ""signature"": ""int"", ""visibility"": ""public"" } ] }
] }";

        const string Corpus = "램프를 켜면 밝기는 3 이다";
        const string Quote = "밝기는 3 이다";

        static ApiCatalog Catalog() => ApiCatalog.FromJson(Json.Parse(CatalogJson));

        static string Plan(params string[] steps) =>
            @"{ ""requirementId"": ""FR-X-001"", ""cases"": [ { ""name"": ""Lamp_Case"", ""pattern"": ""P1"", ""designIndex"": 0, ""steps"": [" + string.Join(",", steps) + "] } ] }";

        const string CreateLamp = @"{ ""op"": ""create"", ""as"": ""lamp"", ""type"": ""Lamp"" }";
        const string CallTurnOn = @"{ ""op"": ""call"", ""target"": ""lamp"", ""method"": ""TurnOn"", ""args"": [3], ""as"": ""ok"" }";
        static readonly string ExpectBrightness =
            @"{ ""op"": ""expect"", ""actual"": { ""target"": ""lamp"", ""member"": ""Brightness"" }, ""is"": ""equal"", ""expected"": 3, ""evidence"": """ + Quote + @""" }";

        static ValidationResult Validate(string planJson, out ExecPlan plan) =>
            ExecPlanValidator.Validate(Json.Parse(planJson), "FR-X-001", 1, Catalog(), Corpus, out plan);

        static string Render(ExecPlan plan) =>
            NUnitRenderer.RenderFile("X", new List<RenderUnit> { new RenderUnit { Plan = plan } }, Catalog(), new RenderOptions());

        [Test]
        public void on_과_awake_는_같은_오브젝트에_붙이고_초기화하는_코드가_된다()
        {
            var json = Plan(CreateLamp,
                @"{ ""op"": ""create"", ""as"": ""sensor"", ""type"": ""Sensor"", ""on"": ""lamp"" }",
                @"{ ""op"": ""awake"", ""target"": ""lamp"" }",
                CallTurnOn, ExpectBrightness);
            var r = Validate(json, out var plan);
            Assert.That(r.IsValid, Is.True, r.ToFeedback());
            var source = Render(plan);
            Assert.That(source, Does.Contain("var sensor = GenHelpers.AddTo<Sensor>(lamp);"));
            Assert.That(source, Does.Contain("GenHelpers.Awake(lamp);"));
        }

        [Test]
        public void on_은_컴포넌트만_붙일_수_있다()
        {
            var r = Validate(Plan(CreateLamp, @"{ ""op"": ""create"", ""as"": ""p"", ""type"": ""Preset"", ""on"": ""lamp"" }", CallTurnOn, ExpectBrightness), out _);
            Assert.That(r.IsValid, Is.False);
            Assert.That(r.ToFeedback(), Does.Contain("컴포넌트가 아니라"));
        }

        [Test]
        public void on_의_대상은_먼저_만들어져_있어야_한다()
        {
            var r = Validate(Plan(@"{ ""op"": ""create"", ""as"": ""bulb"", ""type"": ""Bulb"", ""on"": ""ghost"" }", CreateLamp, CallTurnOn, ExpectBrightness), out _);
            Assert.That(r.IsValid, Is.False);
            Assert.That(r.ToFeedback(), Does.Contain("정의되지 않은 변수"));
        }

        [Test]
        public void 수명주기가_없다고_밝힌_클래스에는_awake_를_쓸_수_없다()
        {
            var r = Validate(Plan(@"{ ""op"": ""create"", ""as"": ""bulb"", ""type"": ""Bulb"" }", @"{ ""op"": ""awake"", ""target"": ""bulb"" }", CreateLamp, CallTurnOn, ExpectBrightness), out _);
            Assert.That(r.IsValid, Is.False);
            Assert.That(r.ToFeedback(), Does.Contain("Awake/OnEnable 이 없다"));
        }

        [Test]
        public void 수명주기를_밝히지_않은_클래스에는_awake_를_막지_않는다()
        {
            var r = Validate(Plan(@"{ ""op"": ""create"", ""as"": ""s"", ""type"": ""Sensor"" }", @"{ ""op"": ""awake"", ""target"": ""s"" }", CreateLamp, @"{ ""op"": ""awake"", ""target"": ""lamp"" }", CallTurnOn, ExpectBrightness), out _);
            Assert.That(r.IsValid, Is.True, r.ToFeedback());
        }

        [Test]
        public void Awake_를_밝힌_컴포넌트는_메서드를_부르기_전에_awake_가_필요하다()
        {
            var r = Validate(Plan(CreateLamp, CallTurnOn, ExpectBrightness), out _);
            Assert.That(r.ToFeedback(), Does.Contain("Lamp 는 Awake 에서 내부 참조를 채운다"));
            var ok = Validate(Plan(CreateLamp, @"{ ""op"": ""awake"", ""target"": ""lamp"" }", CallTurnOn, ExpectBrightness), out _);
            Assert.That(ok.ToFeedback(), Does.Not.Contain("내부 참조"));
        }

        [Test]
        public void 데이터_객체에는_awake_를_쓸_수_없다()
        {
            var r = Validate(Plan(@"{ ""op"": ""create"", ""as"": ""p"", ""type"": ""Preset"" }", @"{ ""op"": ""awake"", ""target"": ""p"" }", CreateLamp, CallTurnOn, ExpectBrightness), out _);
            Assert.That(r.IsValid, Is.False);
            Assert.That(r.ToFeedback(), Does.Contain("컴포넌트가 아니라"));
        }

        [Test]
        public void assume_는_근거_인용_없이_쓰고_Assume_That_코드가_된다()
        {
            var json = Plan(CreateLamp, @"{ ""op"": ""awake"", ""target"": ""lamp"" }", CallTurnOn,
                @"{ ""op"": ""assume"", ""actual"": { ""target"": ""ok"" }, ""is"": ""true"", ""why"": ""켜기에 성공해야 한다"" }",
                ExpectBrightness);
            var r = Validate(json, out var plan);
            Assert.That(r.IsValid, Is.True, r.ToFeedback());
            var source = Render(plan);
            Assert.That(source, Does.Contain("Assume.That(ok, Is.True,"));
            Assert.That(source, Does.Contain("켜기에 성공해야 한다"));
            Assert.That(source, Does.Contain("Assert.That(lamp.Brightness, Is.EqualTo(3),"));
        }

        [Test]
        public void assume_는_첫_expect_보다_앞에만_둘_수_있다()
        {
            var json = Plan(CreateLamp, CallTurnOn, ExpectBrightness,
                @"{ ""op"": ""assume"", ""actual"": { ""target"": ""ok"" }, ""is"": ""true"" }");
            var r = Validate(json, out _);
            Assert.That(r.IsValid, Is.False);
            Assert.That(r.ToFeedback(), Does.Contain("첫 expect 보다 앞에"));
        }

        [Test]
        public void assume_가_너무_많으면_거부한다()
        {
            var assume = @"{ ""op"": ""assume"", ""actual"": { ""target"": ""ok"" }, ""is"": ""true"" }";
            var steps = new List<string> { CreateLamp, CallTurnOn };
            for (var i = 0; i <= ExecPlanValidator.MaxAssumes; i++) steps.Add(assume);
            steps.Add(ExpectBrightness);
            var r = Validate(Plan(steps.ToArray()), out _);
            Assert.That(r.IsValid, Is.False);
            Assert.That(r.ToFeedback(), Does.Contain("assume 는 한 case 에"));
        }

        [Test]
        public void assume_만으로는_검증으로_인정하지_않는다()
        {
            var json = Plan(CreateLamp, CallTurnOn, @"{ ""op"": ""assume"", ""actual"": { ""target"": ""ok"" }, ""is"": ""true"" }");
            var r = Validate(json, out _);
            Assert.That(r.IsValid, Is.False);
            Assert.That(r.ToFeedback(), Does.Contain("검증(expect)이 하나도 없다"));
        }

        [Test]
        public void 카탈로그_수명주기는_기본_클래스_사슬을_합친다()
        {
            var catalog = ApiCatalog.FromJson(Json.Parse(@"{ ""classes"": [
  { ""class"": ""Base"", ""namespace"": ""N"", ""kind"": ""abstract"", ""baseClass"": ""MonoBehaviour"", ""lifecycle"": [""Awake""] },
  { ""class"": ""Child"", ""namespace"": ""N"", ""kind"": ""component"", ""baseClass"": ""Base"", ""lifecycle"": [] },
  { ""class"": ""Plain"", ""namespace"": ""N"", ""kind"": ""component"", ""baseClass"": ""MonoBehaviour"" } ] }"));
            Assert.That(catalog.LifecycleOf("Child"), Does.Contain("Awake"));
            Assert.That(catalog.LifecycleOf("Plain"), Is.Null);
        }

        [Test]
        public void 프롬프트_텍스트에_수명주기와_함께_붙는_컴포넌트가_들어간다()
        {
            var text = Catalog().ToPromptText(new[] { "Lamp", "Bulb" });
            Assert.That(text, Does.Contain("함께 붙는 컴포넌트(RequireComponent): Bulb"));
            Assert.That(text, Does.Contain("수명주기: Awake"));
            // 수명주기가 없다고 밝힌 클래스에는 안내 문구를 붙이지 않는다
            Assert.That(text.Split(new[] { "수명주기:" }, System.StringSplitOptions.None).Length, Is.EqualTo(2));
        }

        [Test]
        public void 프롬프트의_동작_어휘에_새_단계가_안내된다()
        {
            var prompt = PromptBuilder.BuildStage2(new RequirementInput { Id = "FR-X-001", RowText = "행" }, "{}", "목록", null);
            Assert.That(prompt.User, Does.Contain("- awake:"));
            Assert.That(prompt.User, Does.Contain("- assume:"));
            Assert.That(prompt.User, Does.Contain("\"on\""));
        }
    }
}
