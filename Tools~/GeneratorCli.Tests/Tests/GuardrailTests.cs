using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Testing.Shared.Generator;

namespace Testing.Shared.Generator.Tests
{
    /// <summary>
    /// 계획 검증기의 사전 차단 규칙: 열거형 값 이름, awake 의 needs, 이미 붙은 컴포넌트 중복 부착.
    /// 프로젝트와 무관한 가상의 클래스(Dial, Gauge, Lamp, Bulb)로 만든 작은 카탈로그를 쓴다.
    /// </summary>
    [TestFixture]
    public class GuardrailTests
    {
        // Dial: Awake 가 같은 오브젝트의 IGauge 를 요구한다. Gauge: IGauge 구현. Lamp: Bulb 를 RequireComponent 로 자동 부착.
        const string CatalogJson = @"{
  ""enums"": [ { ""name"": ""Mode"", ""namespace"": ""Demo.Core"", ""values"": [""Off"", ""Dim"", ""Full""] },
               { ""name"": ""Unlisted"", ""namespace"": ""Demo.Core"" },
               { ""name"": ""Shade"", ""namespace"": ""Demo.Core"", ""values"": [""Dark"", ""Light""] } ],
  ""classes"": [
  { ""class"": ""Dial"", ""namespace"": ""Demo.Core"", ""kind"": ""component"", ""baseClass"": ""MonoBehaviour"",
    ""lifecycle"": [""Awake""], ""needs"": [""IGauge""],
    ""members"": [ { ""name"": ""Value"", ""memberKind"": ""property"", ""signature"": ""int"", ""visibility"": ""public"" },
                { ""name"": ""Spin"", ""memberKind"": ""method"", ""signature"": ""void Spin()"", ""visibility"": ""public"" },
                { ""name"": ""SetMode"", ""memberKind"": ""method"", ""signature"": ""void SetMode(Mode mode)"", ""visibility"": ""public"" },
                { ""name"": ""Point"", ""memberKind"": ""method"", ""signature"": ""void Point(Transform anchor)"", ""visibility"": ""public"" },
                { ""name"": ""Tick"", ""memberKind"": ""method"", ""signature"": ""void Tick()"", ""visibility"": ""public"", ""needsSet"": [""_input""] },
                { ""name"": ""Decay"", ""memberKind"": ""method"", ""signature"": ""void Decay()"", ""visibility"": ""public"", ""readsTimeDeltaTime"": true } ],
    ""companions"": [""Gauge""],
    ""inject"": [ { ""field"": ""_input"", ""names"": [""_input""], ""type"": ""int"" }, { ""field"": ""_gauge"", ""names"": [""_gauge""], ""type"": ""IGauge"" }, { ""field"": ""_lamp"", ""names"": [""_lamp""], ""type"": ""Lamp"" } ] },
  { ""class"": ""Gauge"", ""namespace"": ""Demo.Core"", ""kind"": ""component"", ""baseClass"": ""MonoBehaviour"", ""implements"": [""IGauge""],
    ""members"": [ { ""name"": ""Reading"", ""memberKind"": ""property"", ""signature"": ""GaugeReading {get}"", ""visibility"": ""public"" } ] },
  { ""class"": ""Lamp"", ""namespace"": ""Demo.Core"", ""kind"": ""component"", ""baseClass"": ""MonoBehaviour"",
    ""requires"": [""Bulb""], ""lifecycle"": [""Awake""],
    ""members"": [ { ""name"": ""Level"", ""memberKind"": ""property"", ""signature"": ""int"", ""visibility"": ""public"" },
                { ""name"": ""Anchor"", ""memberKind"": ""property"", ""signature"": ""Transform {get}"", ""visibility"": ""public"" },
                { ""name"": ""Lit"", ""memberKind"": ""property"", ""signature"": ""bool"", ""visibility"": ""public"",
                  ""needsState"": [ { ""describe"": ""전구가 끼워져 있어야 한다"", ""via"": [ { ""type"": ""Bulb"", ""method"": ""Screw"" } ] } ] } ] },
  { ""class"": ""Bulb"", ""namespace"": ""Demo.Core"", ""kind"": ""component"", ""baseClass"": ""MonoBehaviour"", ""lifecycle"": [],
    ""members"": [ { ""name"": ""Screw"", ""memberKind"": ""method"", ""signature"": ""void Screw()"", ""visibility"": ""public"" } ] },
  { ""class"": ""Preset"", ""namespace"": ""Demo.Data"", ""kind"": ""scriptable"", ""baseClass"": ""ScriptableObject"",
    ""members"": [ { ""name"": ""Mode"", ""memberKind"": ""field"", ""signature"": ""Mode"", ""visibility"": ""public"" },
                { ""name"": ""Tag/Note"", ""names"": [""Tag"", ""Note""], ""memberKind"": ""field"", ""signature"": ""public fields"", ""visibility"": ""public"" } ] }
] }";

        const string Corpus = "다이얼 값은 3 이다";
        const string Quote = "값은 3 이다";

        static ApiCatalog Catalog() => ApiCatalog.FromJson(Json.Parse(CatalogJson));

        static string Plan(params string[] steps) =>
            @"{ ""requirementId"": ""FR-X-001"", ""cases"": [ { ""name"": ""Case_One"", ""pattern"": ""P1"", ""designIndex"": 0, ""steps"": [" + string.Join(",", steps) + "] } ] }";

        static ValidationResult Validate(string planJson) =>
            ExecPlanValidator.Validate(Json.Parse(planJson), "FR-X-001", 1, Catalog(), Corpus, out _);

        const string CreateDial = @"{ ""op"": ""create"", ""as"": ""dial"", ""type"": ""Dial"" }";
        const string AwakeDial = @"{ ""op"": ""awake"", ""target"": ""dial"" }";
        static readonly string ExpectValue =
            @"{ ""op"": ""call"", ""target"": ""dial"", ""method"": ""Spin"", ""args"": [] }," +
            @"{ ""op"": ""expect"", ""actual"": { ""target"": ""dial"", ""member"": ""Value"" }, ""is"": ""equal"", ""expected"": 3, ""evidence"": """ + Quote + @""" }";

        static string EnumPreset(string name) =>
            @"{ ""op"": ""create"", ""as"": ""p"", ""type"": ""Preset"", ""fields"": { ""Mode"": { ""enum"": ""Mode"", ""name"": """ + name + @""" } } }";

        [Test]
        public void 카탈로그에_없는_열거형_값은_거부하고_가능한_값을_알려_준다()
        {
            var r = Validate(Plan(EnumPreset("Blink"), CreateDial, @"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"", ""on"": ""dial"" }", AwakeDial, ExpectValue));
            Assert.That(r.IsValid, Is.False);
            var text = r.ToFeedback();
            Assert.That(text, Does.Contain("Mode 에 Blink 값이 없다"));
            Assert.That(text, Does.Contain("Dim"));
        }

        const string GaugeOnDial = @"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"", ""on"": ""dial"" }";
        const string Measure = @"{ ""op"": ""measureDt"", ""as"": ""dt"" }";
        static string DecayFor(string seconds, string extra = "") =>
            @"{ ""op"": ""call"", ""target"": ""dial"", ""method"": ""Decay"", ""args"": [], ""forSeconds"": " + seconds + extra + " }";
        static readonly string ExpectValueOnly =
            @"{ ""op"": ""expect"", ""actual"": { ""target"": ""dial"", ""member"": ""Value"" }, ""is"": ""equal"", ""expected"": 3, ""evidence"": """ + Quote + @""" }";

        [Test]
        public void forSeconds_는_deltaTime_을_읽는_메서드를_그_시간만큼_프레임마다_반복_호출한다()
        {
            var r = ExecPlanValidator.Validate(Json.Parse(Plan(CreateDial, GaugeOnDial, AwakeDial, Measure, DecayFor("1.5"), ExpectValueOnly)), "FR-X-001", 1, Catalog(), Corpus, out var plan);
            Assert.That(r.IsValid, Is.True, r.ToFeedback());
            var src = NUnitRenderer.RenderFile("X", new List<RenderUnit> { new RenderUnit { Plan = plan } }, Catalog(), new RenderOptions());
            Assert.That(src, Does.Contain("for (int frame = 0, frames = (int)System.Math.Ceiling(1.5 / GenHelpers.MeasureDt()); frame < frames; frame++)\n                dial.Decay();"));
        }

        [Test]
        public void forSeconds_는_시간을_읽지_않는_메서드_measureDt_없음_결과_받기_0초를_거부한다()
        {
            var noDt = Validate(Plan(CreateDial, GaugeOnDial, AwakeDial, Measure,
                @"{ ""op"": ""call"", ""target"": ""dial"", ""method"": ""Spin"", ""args"": [], ""forSeconds"": 1 }", ExpectValueOnly)).ToFeedback();
            Assert.That(noDt, Does.Contain("Time.deltaTime 을 읽지 않아"));
            Assert.That(Validate(Plan(CreateDial, GaugeOnDial, AwakeDial, DecayFor("1"), ExpectValueOnly)).ToFeedback(), Does.Contain("measureDt"));
            Assert.That(Validate(Plan(CreateDial, GaugeOnDial, AwakeDial, Measure, DecayFor("1", @", ""as"": ""result"""), ExpectValueOnly)).ToFeedback(), Does.Contain("결과를 받을 수 없다"));
            Assert.That(Validate(Plan(CreateDial, GaugeOnDial, AwakeDial, Measure, DecayFor("0"), ExpectValueOnly)).ToFeedback(), Does.Contain("0 보다 크고"));
        }

        [Test]
        public void 진입점_모양_안내는_deltaTime_을_읽는_메서드에_forSeconds_모양을_함께_보인다()
        {
            var req = new RequirementInput { Id = "FR-X-001", SeamMethods = new List<string> { "Dial.Decay", "Dial.Spin" } };
            var shapes = GenerationPipeline.SeamShapes(req, Catalog());
            Assert.That(shapes, Does.Contain("{\"op\":\"call\",\"target\":\"dial\",\"method\":\"Decay\",\"args\":[],\"forSeconds\":1.0}"));
            Assert.That(shapes.Split('\n').Count(l => l.Contains("forSeconds")), Is.EqualTo(1));
        }

        [Test]
        public void 형식을_알_수_없는_묶인_멤버나_없는_멤버를_클래스_자리에_넣으면_거부한다()
        {
            var g = @"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"", ""on"": ""dial"" }";
            var p = @"{ ""op"": ""create"", ""as"": ""p"", ""type"": ""Preset"" }";
            var grouped = Validate(Plan(CreateDial, g, p, @"{ ""op"": ""setField"", ""target"": ""dial"", ""field"": ""_lamp"", ""value"": { ""ref"": ""p"", ""member"": ""Tag"" } }", AwakeDial, ExpectValue)).ToFeedback();
            Assert.That(grouped, Does.Contain("Preset.Tag 는 형식을 Lamp 로 확인할 수 없다"));
            var missing = Validate(Plan(CreateDial, g, p, @"{ ""op"": ""setField"", ""target"": ""dial"", ""field"": ""_lamp"", ""value"": { ""ref"": ""p"", ""member"": ""Nope"" } }", AwakeDial, ExpectValue)).ToFeedback();
            Assert.That(missing, Does.Contain("Lamp 로 확인할 수 없다"));
            var lamp = @"{ ""op"": ""create"", ""as"": ""lamp"", ""type"": ""Lamp"" }";
            var ok = Validate(Plan(CreateDial, g, lamp, @"{ ""op"": ""setField"", ""target"": ""dial"", ""field"": ""_lamp"", ""value"": { ""ref"": ""lamp"" } }", AwakeDial, ExpectValue)).ToFeedback();
            Assert.That(ok, Does.Not.Contain("확인할 수 없다"));
        }

        [Test]
        public void 구조화_스키마의_forSeconds_모양은_args_를_필수로_두어_args_뒤에_forSeconds_를_쓸_수_있다()
        {
            var schema = Schemas.Stage2Case(Catalog(), new List<string> { "Dial", "Gauge" }, true, 0);
            var i = schema.IndexOf("\"forSeconds\"", System.StringComparison.Ordinal);
            Assert.That(i, Is.GreaterThan(0));
            var req = schema.IndexOf("\"required\"", i, System.StringComparison.Ordinal);
            var reqText = schema.Substring(req, schema.IndexOf(']', req) - req);
            Assert.That(reqText, Does.Contain("\"args\""));
            Assert.That(reqText.IndexOf("\"args\"", System.StringComparison.Ordinal), Is.LessThan(reqText.IndexOf("\"forSeconds\"", System.StringComparison.Ordinal)));
        }

        [Test]
        public void forSeconds_가_없으면_반복문을_넣지_않는다()
        {
            var r = ExecPlanValidator.Validate(Json.Parse(Plan(CreateDial, GaugeOnDial, AwakeDial, Measure,
                @"{ ""op"": ""call"", ""target"": ""dial"", ""method"": ""Decay"", ""args"": [] }", ExpectValueOnly)), "FR-X-001", 1, Catalog(), Corpus, out var plan);
            Assert.That(r.IsValid, Is.True, r.ToFeedback());
            var src = NUnitRenderer.RenderFile("X", new List<RenderUnit> { new RenderUnit { Plan = plan } }, Catalog(), new RenderOptions());
            Assert.That(src, Does.Not.Contain("frames"));
            Assert.That(src, Does.Contain("            dial.Decay();"));
        }

        [Test]
        public void 다른_열거형_자리에_열거형_값을_넣으면_거부한다()
        {
            var bad = Validate(Plan(CreateDial, @"{ ""op"": ""call"", ""target"": ""dial"", ""method"": ""SetMode"", ""args"": [ { ""enum"": ""Shade"", ""name"": ""Dark"" } ] }", ExpectValue));
            Assert.That(bad.ToFeedback(), Does.Contain("Shade 열거형 값을 넣을 수 없다. Mode 값을 넣는다"));
            var ok = Validate(Plan(CreateDial, @"{ ""op"": ""call"", ""target"": ""dial"", ""method"": ""SetMode"", ""args"": [ { ""enum"": ""Mode"", ""name"": ""Dim"" } ] }", ExpectValue));
            Assert.That(ok.ToFeedback(), Does.Not.Contain("열거형 값을 넣을 수 없다"));
        }

        [Test]
        public void 엔진_형식_자리에_컴포넌트_객체를_넣으면_그_형식_멤버를_알려_준다()
        {
            const string lamp = @"{ ""op"": ""create"", ""as"": ""lamp"", ""type"": ""Lamp"" }";
            var bad = Validate(Plan(CreateDial, lamp, @"{ ""op"": ""call"", ""target"": ""dial"", ""method"": ""Point"", ""args"": [ { ""ref"": ""lamp"" } ] }", ExpectValue));
            var text = bad.ToFeedback();
            Assert.That(text, Does.Contain("Lamp 객체는 Transform 가 아니다"));
            Assert.That(text, Does.Contain(@"{""ref"":""lamp"",""member"":""Anchor""}"));
            var ok = Validate(Plan(CreateDial, lamp, @"{ ""op"": ""call"", ""target"": ""dial"", ""method"": ""Point"", ""args"": [ { ""ref"": ""lamp"", ""member"": ""Anchor"" } ] }", ExpectValue));
            Assert.That(ok.ToFeedback(), Does.Not.Contain("가 아니다"));
        }

        [Test]
        public void 열거형_멤버를_클래스_자리에_넣으면_거부한다()
        {
            const string g = @"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"", ""on"": ""dial"" }";
            var bad = Validate(Plan(CreateDial, g, EnumPreset("Dim"), @"{ ""op"": ""setField"", ""target"": ""dial"", ""field"": ""_lamp"", ""value"": { ""ref"": ""p"", ""member"": ""Mode"" } }", AwakeDial, ExpectValue));
            Assert.That(bad.ToFeedback(), Does.Contain("Preset.Mode 는 Mode 형식이다"));
        }

        [Test]
        public void 인터페이스_필드에_구현_객체의_다른_형식_멤버를_넣으면_객체를_그대로_넣으라고_알려_준다()
        {
            const string g = @"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"", ""on"": ""dial"" }";
            var bad = Validate(Plan(CreateDial, g, @"{ ""op"": ""setField"", ""target"": ""dial"", ""field"": ""_gauge"", ""value"": { ""ref"": ""g"", ""member"": ""Reading"" } }", AwakeDial, ExpectValue));
            Assert.That(bad.ToFeedback(), Does.Contain("Gauge.Reading 는 GaugeReading 형식이다"));
            Assert.That(bad.ToFeedback(), Does.Contain("{\"ref\":\"g\"}"));
            var ok = Validate(Plan(CreateDial, g, @"{ ""op"": ""setField"", ""target"": ""dial"", ""field"": ""_gauge"", ""value"": { ""ref"": ""g"" } }", AwakeDial, ExpectValue));
            Assert.That(ok.ToFeedback(), Does.Not.Contain("형식이다"));
        }

        [Test]
        public void 열거형_멤버와_문자열을_비교하는_기대값은_열거형_값으로_바꾼다()
        {
            var w = (Dictionary<string, object>)Json.Parse(Plan(@"{ ""op"": ""create"", ""as"": ""p"", ""type"": ""Preset"" }",
                @"{ ""op"": ""expect"", ""actual"": { ""target"": ""p"", ""member"": ""Mode"" }, ""is"": ""equal"", ""expected"": ""Dim"" }"));
            ResponseNormalizer.FixEnumStrings(w, Catalog());
            var step = (Dictionary<string, object>)((List<object>)((Dictionary<string, object>)((List<object>)w["cases"])[0])["steps"])[1];
            Assert.That(Json.ReSerialize(step["expected"]), Does.Contain("\"enum\":\"Mode\"").And.Contain("\"name\":\"Dim\""));
        }

        [Test]
        public void 숫자_멤버에_문자열_기대값은_거부한다()
        {
            var r = Validate(Plan(CreateDial, @"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"", ""on"": ""dial"" }", AwakeDial,
                @"{ ""op"": ""call"", ""target"": ""dial"", ""method"": ""Spin"", ""args"": [] }",
                @"{ ""op"": ""expect"", ""actual"": { ""target"": ""dial"", ""member"": ""Value"" }, ""is"": ""equal"", ""expected"": ""{expr: 1 / 2}"", ""evidence"": """ + Quote + @""" }"));
            Assert.That(r.ToFeedback(), Does.Contain("문자열을 기대할 수 없다"));
        }

        [Test]
        public void 카탈로그에_있는_열거형_값은_통과한다()
        {
            var r = Validate(Plan(EnumPreset("Dim"), CreateDial, @"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"", ""on"": ""dial"" }", AwakeDial, ExpectValue));
            Assert.That(r.IsValid, Is.True, r.ToFeedback());
        }

        [Test]
        public void 값_목록을_밝히지_않은_열거형은_막지_않는다()
        {
            var json = Plan(@"{ ""op"": ""create"", ""as"": ""p"", ""type"": ""Preset"", ""fields"": { ""Mode"": { ""enum"": ""Unlisted"", ""name"": ""Whatever"" } } }",
                CreateDial, @"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"", ""on"": ""dial"" }", AwakeDial, ExpectValue);
            Assert.That(Validate(json).IsValid, Is.True);
        }

        [Test]
        public void needs_를_채우지_않고_awake_하면_거부하고_붙일_수_있는_클래스를_알려_준다()
        {
            var r = Validate(Plan(CreateDial, AwakeDial, ExpectValue));
            Assert.That(r.IsValid, Is.False);
            var text = r.ToFeedback();
            Assert.That(text, Does.Contain("IGauge"));
            Assert.That(text, Does.Contain("Gauge"));
        }

        [Test]
        public void needs_를_따로_만든_오브젝트에_붙이면_채운_것이_아니다()
        {
            var r = Validate(Plan(CreateDial, @"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"" }", AwakeDial, ExpectValue));
            Assert.That(r.IsValid, Is.False);
            Assert.That(r.ToFeedback(), Does.Contain("Awake 는 같은 오브젝트에 IGauge"));
        }

        [Test]
        public void needs_를_awake_뒤에_붙이면_거부한다()
        {
            var r = Validate(Plan(CreateDial, AwakeDial, @"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"", ""on"": ""dial"" }", ExpectValue));
            Assert.That(r.IsValid, Is.False);
            Assert.That(r.ToFeedback(), Does.Contain("Awake 는 같은 오브젝트에 IGauge"));
        }

        [Test]
        public void needs_를_on_으로_먼저_붙이면_통과한다()
        {
            var r = Validate(Plan(CreateDial, @"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"", ""on"": ""dial"" }", AwakeDial, ExpectValue));
            Assert.That(r.IsValid, Is.True, r.ToFeedback());
        }

        [Test]
        public void 짝을_먼저_만들고_본체를_거기에_붙여도_needs_를_채운_것이다()
        {
            var r = Validate(Plan(@"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"" }",
                @"{ ""op"": ""create"", ""as"": ""dial"", ""type"": ""Dial"", ""on"": ""g"" }", AwakeDial, ExpectValue));
            Assert.That(r.IsValid, Is.True, r.ToFeedback());
        }

        [Test]
        public void RequireComponent_로_자동_부착되는_클래스를_또_붙이면_거부한다()
        {
            var r = Validate(Plan(@"{ ""op"": ""create"", ""as"": ""lamp"", ""type"": ""Lamp"" }",
                @"{ ""op"": ""create"", ""as"": ""bulb"", ""type"": ""Bulb"", ""on"": ""lamp"" }", CreateDial, @"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"", ""on"": ""dial"" }", AwakeDial, ExpectValue));
            Assert.That(r.IsValid, Is.False);
            Assert.That(r.ToFeedback(), Does.Contain("이미 붙어 있다"));
        }

        [Test]
        public void 요구되는_컴포넌트를_먼저_만들고_본체를_거기에_붙이는_것은_허용한다()
        {
            var r = Validate(Plan(@"{ ""op"": ""create"", ""as"": ""bulb"", ""type"": ""Bulb"" }",
                @"{ ""op"": ""create"", ""as"": ""lamp"", ""type"": ""Lamp"", ""on"": ""bulb"" }", CreateDial, @"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"", ""on"": ""dial"" }", AwakeDial, ExpectValue));
            Assert.That(r.IsValid, Is.True, r.ToFeedback());
        }

        [Test]
        public void 프롬프트에_needs_와_열거형_값이_담긴다()
        {
            var text = Catalog().ToPromptText(new[] { "Dial", "Gauge" });
            Assert.That(text, Does.Contain("needs): IGauge"));
            Assert.That(text, Does.Contain("구현하는 인터페이스: IGauge"));
            Assert.That(text, Does.Contain("Mode: Off, Dim, Full"));
        }

        const string TickDial = @"{ ""op"": ""call"", ""target"": ""dial"", ""method"": ""Tick"", ""args"": [] }";
        static readonly string ExpectOnly =
            @"{ ""op"": ""expect"", ""actual"": { ""target"": ""dial"", ""member"": ""Value"" }, ""is"": ""equal"", ""expected"": 3, ""evidence"": """ + Quote + @""" }";

        [Test]
        public void needsSet_필드를_넣지_않고_메서드를_부르면_거부한다()
        {
            var r = Validate(Plan(CreateDial, @"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"", ""on"": ""dial"" }", AwakeDial, TickDial, ExpectOnly));
            Assert.That(r.IsValid, Is.False);
            Assert.That(r.ToFeedback(), Does.Contain("_input"));
            Assert.That(r.ToFeedback(), Does.Contain("setField"));
        }

        [Test]
        public void needsSet_필드를_먼저_넣으면_통과한다()
        {
            var r = Validate(Plan(CreateDial, @"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"", ""on"": ""dial"" }", AwakeDial,
                @"{ ""op"": ""setField"", ""target"": ""dial"", ""field"": ""_input"", ""value"": 1 }", TickDial, ExpectOnly));
            Assert.That(r.IsValid, Is.True, r.ToFeedback());
        }

        [Test]
        public void 카탈로그의_companions_를_따라간다()
        {
            Assert.That(string.Join(",", Catalog().CompanionsOf("Dial")), Is.EqualTo("Gauge"));
            Assert.That(Catalog().CompanionsOf("Lamp").Count, Is.EqualTo(0));
        }

        const string ExpectLit =
            @"{ ""op"": ""expect"", ""actual"": { ""target"": ""lamp"", ""member"": ""Lit"" }, ""is"": ""true"", ""evidence"": """ + Quote + @""" }";

        [Test]
        public void needsState_상태를_만들지_않고_읽으면_거부하고_만드는_방법을_알려_준다()
        {
            var r = Validate(Plan(@"{ ""op"": ""create"", ""as"": ""lamp"", ""type"": ""Lamp"" }", ExpectLit));
            Assert.That(r.IsValid, Is.False);
            var text = r.ToFeedback();
            Assert.That(text, Does.Contain("전구가 끼워져 있어야 한다"));
            Assert.That(text, Does.Contain("Bulb.Screw 호출"));
        }

        [Test]
        public void needsState_같은_오브젝트의_짝에서_상태를_만들면_통과한다()
        {
            var r = Validate(Plan(
                @"{ ""op"": ""create"", ""as"": ""bulb"", ""type"": ""Bulb"" }",
                @"{ ""op"": ""create"", ""as"": ""lamp"", ""type"": ""Lamp"", ""on"": ""bulb"" }",
                @"{ ""op"": ""call"", ""target"": ""bulb"", ""method"": ""Screw"", ""args"": [] }", ExpectLit));
            Assert.That(r.IsValid, Is.True, r.ToFeedback());
        }

        [Test]
        public void needsState_다른_오브젝트의_짝에서_만든_상태는_인정하지_않는다()
        {
            var r = Validate(Plan(
                @"{ ""op"": ""create"", ""as"": ""other"", ""type"": ""Bulb"" }",
                @"{ ""op"": ""create"", ""as"": ""lamp"", ""type"": ""Lamp"" }",
                @"{ ""op"": ""call"", ""target"": ""other"", ""method"": ""Screw"", ""args"": [] }", ExpectLit));
            Assert.That(r.IsValid, Is.False);
            Assert.That(r.ToFeedback(), Does.Contain("Bulb.Screw 호출"));
        }

        [Test]
        public void 프롬프트에_needsState_안내가_담긴다()
        {
            var text = Catalog().ToPromptText(new[] { "Lamp" });
            Assert.That(text, Does.Contain("읽기 전에 필요: 전구가 끼워져 있어야 한다"));
            Assert.That(text, Does.Contain("Bulb.Screw 호출"));
        }

        [Test]
        public void expected_안에_expectedMinus_를_넣으면_올바른_모양을_알려_준다()
        {
            var r = Validate(Plan(CreateDial, @"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"", ""on"": ""dial"" }", AwakeDial,
                @"{ ""op"": ""setField"", ""target"": ""dial"", ""field"": ""_input"", ""value"": 1 }", TickDial,
                @"{ ""op"": ""measureDt"", ""as"": ""dt"" }",
                @"{ ""op"": ""expect"", ""actual"": { ""target"": ""dial"", ""member"": ""Value"" }, ""is"": ""approx"", ""tolerance"": 0.01,
                    ""expected"": { ""expectedMinus"": { ""value"": 3, ""dt"": ""dt"" } }, ""evidence"": """ + Quote + @""" }"));
            Assert.That(r.IsValid, Is.False);
            var text = r.ToFeedback();
            Assert.That(text, Does.Contain("expected 안에 expectedMinus 를 넣을 수 없다"));
            Assert.That(text, Does.Contain("같은 층의 키"));
        }

        [Test]
        public void expectedMinus_를_expected_와_같은_층에_두면_통과한다()
        {
            var r = Validate(Plan(CreateDial, @"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"", ""on"": ""dial"" }", AwakeDial,
                @"{ ""op"": ""setField"", ""target"": ""dial"", ""field"": ""_input"", ""value"": 1 }", TickDial,
                @"{ ""op"": ""measureDt"", ""as"": ""dt"" }", DecayDial,
                @"{ ""op"": ""expect"", ""actual"": { ""target"": ""dial"", ""member"": ""Value"" }, ""is"": ""approx"", ""tolerance"": 0.01,
                    ""expectedMinus"": { ""value"": 3, ""dt"": ""dt"" }, ""evidence"": """ + Quote + @""" }"));
            Assert.That(r.IsValid, Is.True, r.ToFeedback());
        }

        const string DecayDial = @"{ ""op"": ""call"", ""target"": ""dial"", ""method"": ""Decay"", ""args"": [] }";

        [Test]
        public void deltaTime_을_읽는_호출_없이_시작값_빼기_dt_를_기대하면_거부한다()
        {
            var r = Validate(Plan(CreateDial, @"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"", ""on"": ""dial"" }", AwakeDial,
                @"{ ""op"": ""setField"", ""target"": ""dial"", ""field"": ""_input"", ""value"": 1 }", TickDial,
                @"{ ""op"": ""measureDt"", ""as"": ""dt"" }",
                @"{ ""op"": ""expect"", ""actual"": { ""target"": ""dial"", ""member"": ""Value"" }, ""is"": ""approx"", ""tolerance"": 0.01,
                    ""expectedMinus"": { ""value"": 3, ""dt"": ""dt"" }, ""evidence"": """ + Quote + @""" }"));
            Assert.That(r.ToFeedback(), Does.Contain("값이 줄어들 이유가 없다"));
        }

        [Test]
        public void 주입한_값을_동작_없이_그대로_확인하면_거부한다()
        {
            var r = Validate(Plan(CreateDial, @"{ ""op"": ""create"", ""as"": ""g"", ""type"": ""Gauge"", ""on"": ""dial"" }", AwakeDial,
                @"{ ""op"": ""setField"", ""target"": ""dial"", ""field"": ""_input"", ""value"": 1 }",
                @"{ ""op"": ""expect"", ""actual"": { ""target"": ""dial"", ""member"": ""_input"" }, ""is"": ""equal"", ""expected"": 1, ""evidence"": """ + Quote + @""" }"));
            Assert.That(r.ToFeedback(), Does.Contain("동작 없이 그대로 확인한다"));
        }

        [Test]
        public void 프롬프트에_needsSet_안내가_담긴다()
        {
            Assert.That(Catalog().ToPromptText(new[] { "Dial" }), Does.Contain("호출 전에 setField 로 _input"));
        }
    }
}
