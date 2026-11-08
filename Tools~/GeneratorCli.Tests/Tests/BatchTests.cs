using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Testing.Shared.Generator;

namespace Testing.Shared.Generator.Tests
{
    /// <summary>호출 단위(requirement | module | all) 설정에 따른 호출 횟수와 재시도 범위, 결과 동일성.</summary>
    [TestFixture]
    public class BatchTests
    {
        static readonly Dictionary<string, string[]> Targets = new Dictionary<string, string[]>
        {
            { "FR-FRESH-001", new[] { "IngredientItem", "IngredientDefinition" } },
            { "FR-FRESH-002", new[] { "IngredientItem", "IngredientDefinition" } },
            { "FR-COOK-003", new[] { "CuttingStation", "IngredientItem", "IngredientDefinition" } },
            { "FR-DROP-017", new[] { "ThrownItem" } },
            { "FR-INT-007", new[] { "PlayerInteraction", "PlayerHands", "IngredientItem", "IngredientDefinition" } },
        };

        // 모듈 묶음의 순서가 입력 순서를 따르므로 FRESH 가 먼저 나오게 둔다.
        static readonly string[] Order = { "FR-FRESH-001", "FR-FRESH-002", "FR-FRESH-005", "FR-COOK-003", "FR-DROP-017", "FR-INT-007" };

        static List<BatchItem> Items()
        {
            return Order.Select(id => new BatchItem
            {
                Requirement = Fx.Requirement(id),
                Module = Fx.Module(id),
                TargetClasses = Targets.ContainsKey(id) ? Targets[id] : null,
                DesignOnly = id == "FR-FRESH-005",
            }).ToList();
        }

        static string Wrap(string key, IEnumerable<string> jsons) => "{\"" + key + "\":[" + string.Join(",", jsons) + "]}";

        static string Designs(params string[] ids) => Wrap("designs", ids.Select(i => Fx.Mock(i + ".design")));
        static string Plans(params string[] ids) => Wrap("plans", ids.Select(i => Fx.Mock(i + ".plan")));

        static ScriptedClient PerRequirement()
        {
            var c = new ScriptedClient();
            foreach (var id in Order)
            {
                c.Add(id, "design", Fx.Mock(id + ".design"));
                if (Targets.ContainsKey(id)) c.Add(id, "plan", Fx.Mock(id + ".plan"));
            }
            return c;
        }

        static ScriptedClient PerModule()
        {
            return new ScriptedClient()
                .Add("FR-FRESH-001+FR-FRESH-002+FR-FRESH-005", "design", Designs("FR-FRESH-001", "FR-FRESH-002", "FR-FRESH-005"))
                .Add("FR-COOK-003", "design", Designs("FR-COOK-003"))
                .Add("FR-DROP-017", "design", Designs("FR-DROP-017"))
                .Add("FR-INT-007", "design", Designs("FR-INT-007"))
                .Add("FR-FRESH-001+FR-FRESH-002", "plan", Plans("FR-FRESH-001", "FR-FRESH-002"))
                .Add("FR-COOK-003", "plan", Plans("FR-COOK-003"))
                .Add("FR-DROP-017", "plan", Plans("FR-DROP-017"))
                .Add("FR-INT-007", "plan", Plans("FR-INT-007"));
        }

        static ScriptedClient All()
        {
            return new ScriptedClient()
                .Add(string.Join("+", Order), "design", Designs(Order))
                .Add("FR-FRESH-001+FR-FRESH-002+FR-COOK-003+FR-DROP-017+FR-INT-007", "plan",
                     Plans("FR-FRESH-001", "FR-FRESH-002", "FR-COOK-003", "FR-DROP-017", "FR-INT-007"));
        }

        static string Render(BatchResult b)
        {
            var units = b.Results.Where(r => r.Plan != null).OrderBy(r => r.RequirementId)
                .Select(r => new RenderUnit { Plan = r.Plan, Design = r.Design }).ToList();
            return NUnitRenderer.RenderFile("X", units, Fx.Catalog, new RenderOptions());
        }

        [Test]
        public void 요구사항_단위는_요구사항마다_호출한다()
        {
            var client = PerRequirement();
            var b = BatchRunner.Run(client, Items(), Fx.Catalog, CallGranularity.Requirement, new PipelineOptions());
            Assert.That(b.Calls, Is.EqualTo(6 + 5), "1단계 6회 + 2단계 5회");
            Assert.That(b.Results.All(r => r.Design1.Ok), Is.True);
            Assert.That(b.Results.Count(r => r.Plan2.Ok), Is.EqualTo(5));
        }

        [Test]
        public void 모듈_단위는_모듈마다_호출한다()
        {
            var b = BatchRunner.Run(PerModule(), Items(), Fx.Catalog, CallGranularity.Module, new PipelineOptions());
            Assert.That(b.Calls, Is.EqualTo(4 + 4), "1단계 4회(모듈 4개) + 2단계 4회");
            Assert.That(b.Results.All(r => r.Design1.Ok), Is.True);
            Assert.That(b.Results.Count(r => r.Plan2.Ok), Is.EqualTo(5));
        }

        [Test]
        public void 전체_단위는_단계마다_한번씩_호출한다()
        {
            var b = BatchRunner.Run(All(), Items(), Fx.Catalog, CallGranularity.All, new PipelineOptions());
            Assert.That(b.Calls, Is.EqualTo(2));
            Assert.That(b.Results.Count(r => r.Plan2.Ok), Is.EqualTo(5));
        }

        [Test]
        public void 호출_단위가_달라도_모델_응답이_같으면_같은_코드가_나온다()
        {
            var a = Render(BatchRunner.Run(PerRequirement(), Items(), Fx.Catalog, CallGranularity.Requirement, new PipelineOptions()));
            var m = Render(BatchRunner.Run(PerModule(), Items(), Fx.Catalog, CallGranularity.Module, new PipelineOptions()));
            var all = Render(BatchRunner.Run(All(), Items(), Fx.Catalog, CallGranularity.All, new PipelineOptions()));
            Assert.That(m, Is.EqualTo(a));
            Assert.That(all, Is.EqualTo(a));
        }

        [Test]
        public void 묶음에서_틀린_것만_다시_받는다()
        {
            // 모듈 FRESH 의 2단계에서 FR-FRESH-002 만 틀린 계획을 낸다
            var bad = Fx.Mock("bad.unknown-op").Replace("FR-FRESH-001", "FR-FRESH-002");
            var client = new ScriptedClient()
                .Add("FR-FRESH-001+FR-FRESH-002+FR-FRESH-005", "design", Designs("FR-FRESH-001", "FR-FRESH-002", "FR-FRESH-005"))
                .Add("FR-FRESH-001+FR-FRESH-002", "plan", Wrap("plans", new[] { Fx.Mock("FR-FRESH-001.plan"), bad }))
                .Add("FR-FRESH-002", "plan", Plans("FR-FRESH-002"));

            var items = Items().Where(i => i.Module == "FRESH").ToList();
            var b = BatchRunner.Run(client, items, Fx.Catalog, CallGranularity.Module, new PipelineOptions());

            var r1 = b.Results.Single(r => r.RequirementId == "FR-FRESH-001");
            var r2 = b.Results.Single(r => r.RequirementId == "FR-FRESH-002");
            Assert.That(r1.Plan2.Ok && r2.Plan2.Ok, Is.True);
            Assert.That(r1.Plan2.Attempts, Is.EqualTo(1));
            Assert.That(r2.Plan2.Attempts, Is.EqualTo(2));
            Assert.That(r2.Plan2.Feedbacks[0], Does.Contain("[FR-FRESH-002]"));

            var retry = client.Requests.Last();
            Assert.That(retry.RequirementId, Is.EqualTo("FR-FRESH-002"), "재시도 요청에는 틀린 요구사항만 담긴다");
            Assert.That(retry.User, Does.Not.Contain("## 요구사항 FR-FRESH-001"));
        }

        [Test]
        public void 응답에_요구사항이_빠지면_그것만_다시_요청한다()
        {
            var client = new ScriptedClient()
                .Add("FR-FRESH-001+FR-FRESH-002", "design", Designs("FR-FRESH-001"))
                .Add("FR-FRESH-002", "design", Designs("FR-FRESH-002"));
            var items = Items().Where(i => i.Requirement.Id.StartsWith("FR-FRESH-00") && i.Requirement.Id != "FR-FRESH-005").ToList();
            foreach (var i in items) i.DesignOnly = true;

            var b = BatchRunner.Run(client, items, Fx.Catalog, CallGranularity.Module, new PipelineOptions());
            Assert.That(b.Results.All(r => r.Design1.Ok), Is.True);
            Assert.That(b.Calls, Is.EqualTo(2));
            Assert.That(client.Requests.Last().RequirementId, Is.EqualTo("FR-FRESH-002"), "빠진 것만 다시 요청한다");
            Assert.That(client.Requests.Last().User, Does.Contain("FR-FRESH-002 의 객체가 없다"));
        }

        [Test]
        public void 토큰_합계를_센다()
        {
            var b = BatchRunner.Run(All(), Items(), Fx.Catalog, CallGranularity.All, new PipelineOptions());
            Assert.That(b.InputTokens, Is.GreaterThan(0));
            Assert.That(b.OutputTokens, Is.GreaterThan(0));
        }
    }
}
