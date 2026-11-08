using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Testing.Shared.Generator;

namespace Testing.Shared.Generator.Tests
{
    [TestFixture]
    public class JsonTests
    {
        [Test]
        public void Parse_기본값()
        {
            var o = (Dictionary<string, object>)Json.Parse("{\"a\":1.5,\"b\":[true,null,\"가\\n\"],\"c\":{}}");
            Assert.That(o["a"], Is.EqualTo(1.5));
            var b = (List<object>)o["b"];
            Assert.That(b[0], Is.EqualTo(true));
            Assert.That(b[1], Is.Null);
            Assert.That(b[2], Is.EqualTo("가\n"));
        }

        [Test]
        public void Parse_문법오류는_예외()
        {
            Assert.Throws<JsonParseException>(() => Json.Parse("{\"a\":}"));
        }

        [Test]
        public void ExtractObject_코드펜스와_설명을_걷어낸다()
        {
            var text = "설명입니다\n```json\n{\"a\": {\"b\": \"}\"}}\n```\n끝";
            Assert.That(Json.ExtractObject(text), Is.EqualTo("{\"a\": {\"b\": \"}\"}}"));
        }

        [Test]
        public void ExtractObject_객체가_없으면_null()
        {
            Assert.That(Json.ExtractObject("없음"), Is.Null);
        }
    }

    [TestFixture]
    public class CatalogTests
    {
        [Test]
        public void 카탈로그를_읽는다()
        {
            Assert.That(Fx.Catalog.Has("IngredientItem"), Is.True);
            Assert.That(Fx.Catalog.Has("FakeIntentSource"), Is.True);
            Assert.That(Fx.Catalog.Has("NoSuchClass"), Is.False);
        }

        [Test]
        public void 프롬프트_텍스트에_클래스가_들어간다()
        {
            var text = Fx.Catalog.ToPromptText(new[] { "IngredientItem" });
            Assert.That(text, Does.Contain("IngredientItem"));
            Assert.That(text, Does.Contain("Initialize"));
        }

        [Test]
        public void 인용_정규화()
        {
            var corpus = SpecText.Normalize("거리 계산에서 높이 차이를 **0.45배**로 셈 | 표");
            Assert.That(SpecText.ContainsQuote(corpus, "높이 차이를 0.45배로 셈"), Is.True);
            Assert.That(SpecText.ContainsQuote(corpus, "높이 차이를 0.5배로 셈"), Is.False);
        }
    }

    /// <summary>모의 응답 5건(+C 1건)을 전 구간에 통과시킨다.</summary>
    [TestFixture]
    public class PilotTests
    {
        static readonly string[] RuntimeIds = { "FR-FRESH-001", "FR-FRESH-002", "FR-COOK-003", "FR-DROP-017", "FR-INT-007" };
        public static readonly Dictionary<string, string[]> Targets = new Dictionary<string, string[]>
        {
            { "FR-FRESH-001", new[] { "IngredientItem", "IngredientDefinition" } },
            { "FR-FRESH-002", new[] { "IngredientItem", "IngredientDefinition" } },
            { "FR-COOK-003", new[] { "CuttingStation", "IngredientItem", "IngredientDefinition" } },
            { "FR-DROP-017", new[] { "ThrownItem" } },
            { "FR-INT-007", new[] { "PlayerInteraction", "PlayerHands", "IngredientItem", "IngredientDefinition" } },
        };

        static ScriptedClient Client()
        {
            var c = new ScriptedClient();
            foreach (var id in RuntimeIds) c.Add(id, "design", Fx.Mock(id + ".design")).Add(id, "plan", Fx.Mock(id + ".plan"));
            c.Add("FR-FRESH-005", "design", Fx.Mock("FR-FRESH-005.design"));
            return c;
        }

        [Test]
        public void 다섯건이_한번에_통과한다()
        {
            var client = Client();
            var units = new List<RenderUnit>();
            var log = new StringBuilder();
            foreach (var id in RuntimeIds)
            {
                var r = GenerationPipeline.Run(client, Fx.Requirement(id), Fx.Catalog, Targets[id], false, new PipelineOptions());
                log.AppendLine(id + " design=" + r.Design1.Ok + "(" + r.Design1.Attempts + ") plan=" + r.Plan2.Ok + "(" + r.Plan2.Attempts + ")");
                foreach (var f in r.Design1.Feedbacks.Concat(r.Plan2.Feedbacks)) log.AppendLine("   " + f.Replace("\n", "\n   "));
                Assert.That(r.Design1.Ok, Is.True, log.ToString());
                Assert.That(r.Plan2.Ok, Is.True, log.ToString());
                Assert.That(r.Design1.Attempts, Is.EqualTo(1));
                Assert.That(r.Plan2.Attempts, Is.EqualTo(1));
                units.Add(new RenderUnit { Plan = r.Plan, Design = r.Design });
            }

            var source = NUnitRenderer.RenderFile("PilotGeneratedTests", units, Fx.Catalog, new RenderOptions { ModelTag = "mock" });
            Directory.CreateDirectory("out");
            File.WriteAllText(Path.Combine("out", "PilotGeneratedTests.cs"), source, new UTF8Encoding(false));

            var errors = Fx.SyntaxErrors(source);
            Assert.That(errors, Is.Empty, string.Join("\n", errors));
            Assert.That(source, Does.Contain("[Test, Requirement(\"FR-DROP-017\"), Tc(\"GEN-FR-DROP-017-01\")]"));
            Assert.That(source, Does.Contain("GenHelpers.MeasureDt()"));
            Assert.That(source, Does.Contain("LogAssert.Expect(LogType.Error"));
        }

        [Test]
        public void C분류는_설계만_만든다()
        {
            var client = Client();
            var r = GenerationPipeline.Run(client, Fx.Requirement("FR-FRESH-005"), Fx.Catalog, null, true, new PipelineOptions());
            Assert.That(r.Design1.Ok, Is.True);
            Assert.That(r.Plan, Is.Null);
            Assert.That(client.Requests.Count(q => q.Stage == "plan"), Is.EqualTo(0));
            Assert.That(r.Design.TestCases.Count, Is.EqualTo(1));
        }

        [Test]
        public void 같은_입력이면_같은_코드가_나온다()
        {
            string Make()
            {
                var r = GenerationPipeline.Run(Client(), Fx.Requirement("FR-DROP-017"), Fx.Catalog, Targets["FR-DROP-017"], false, new PipelineOptions());
                return NUnitRenderer.RenderFile("X", new List<RenderUnit> { new RenderUnit { Plan = r.Plan, Design = r.Design } }, Fx.Catalog, new RenderOptions());
            }
            Assert.That(Make(), Is.EqualTo(Make()));
        }
    }

    /// <summary>틀린 응답은 거부되고, 피드백과 함께 다시 받으면 통과한다.</summary>
    [TestFixture]
    public class RejectionTests
    {
        const string Id = "FR-FRESH-001";
        static readonly string[] Target = { "IngredientItem", "IngredientDefinition" };

        static RequirementResult Run(string badName, bool thenGood, out ScriptedClient client)
        {
            client = new ScriptedClient().Add(Id, "design", Fx.Mock(Id + ".design"));
            if (thenGood) client.Add(Id, "plan", Fx.Mock(badName), Fx.Mock(Id + ".plan"));
            else client.Add(Id, "plan", Fx.Mock(badName));
            return GenerationPipeline.Run(client, Fx.Requirement(Id), Fx.Catalog, Target, false, new PipelineOptions());
        }

        [TestCase("bad.unknown-op", "runShell")]
        [TestCase("bad.unknown-method", "Tick")]
        [TestCase("bad.invented-evidence", "신선도가")]
        [TestCase("bad.no-measure", "measureDt")]
        [TestCase("bad.undefined-var", "ghost")]
        [TestCase("bad.private-via-call", "RefreshModel")]
        public void 틀린_응답은_거부되고_피드백에_원인이_담긴다(string bad, string keyword)
        {
            var r = Run(bad, true, out var client);
            Assert.That(r.Plan2.Attempts, Is.EqualTo(2), "첫 시도는 거부되고 두 번째에 통과해야 한다");
            Assert.That(r.Plan2.Ok, Is.True);
            Assert.That(r.Plan2.Feedbacks.Count, Is.EqualTo(1));
            Assert.That(r.Plan2.Feedbacks[0], Does.Contain(keyword), r.Plan2.Feedbacks[0]);
            // 두 번째 요청 프롬프트에 직전 문제가 실려 있어야 한다
            var second = client.Requests.Last(q => q.Stage == "plan");
            Assert.That(second.User, Does.Contain("직전 응답의 문제"));
            File.AppendAllText("rejections.log", "## " + bad + "\n" + r.Plan2.Feedbacks[0] + "\n\n", new UTF8Encoding(false));
        }

        [Test]
        public void 끝까지_틀리면_재시도_한도에서_멈춘다()
        {
            var r = Run("bad.unknown-op", false, out var client);
            Assert.That(r.Plan2.Ok, Is.False);
            Assert.That(r.Plan2.Attempts, Is.EqualTo(3), "첫 시도 + 재시도 2회");
            Assert.That(r.Plan, Is.Null);
        }

        [Test]
        public void 설계의_근거가_가짜면_2단계로_넘어가지_않는다()
        {
            var fake = Fx.Mock(Id + ".design").Replace("매 프레임 남은 시간 감소", "신선도는 초당 3씩 감소");
            var client = new ScriptedClient().Add(Id, "design", fake).Add(Id, "plan", Fx.Mock(Id + ".plan"));
            var r = GenerationPipeline.Run(client, Fx.Requirement(Id), Fx.Catalog, Target, false, new PipelineOptions());
            Assert.That(r.Design1.Ok, Is.False);
            Assert.That(r.Design1.Attempts, Is.EqualTo(3));
            Assert.That(client.Requests.Count(q => q.Stage == "plan"), Is.EqualTo(0));
        }

        [Test]
        public void JSON이_깨지면_문법_오류로_피드백한다()
        {
            var client = new ScriptedClient().Add(Id, "design", "{\"requirementId\": ", Fx.Mock(Id + ".design"));
            var r = GenerationPipeline.Run(client, Fx.Requirement(Id), Fx.Catalog, null, true, new PipelineOptions());
            Assert.That(r.Design1.Ok, Is.True);
            Assert.That(r.Design1.Attempts, Is.EqualTo(2));
            Assert.That(r.Design1.Feedbacks[0], Does.Contain("JSON"));
        }
    }
}
