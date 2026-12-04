using System.Linq;
using NUnit.Framework;
using Testing.Shared.Generator;

namespace Testing.Shared.Generator.Tests
{
    /// <summary>검증된 case 예시 고르기: 같은 요구사항 제외, 클래스 겹침 순, 요구사항당 하나.</summary>
    [TestFixture]
    public class ExampleTests
    {
        const string PoolJson = @"[
  { ""requirementId"": ""FR-A-001"", ""module"": ""A"", ""title"": ""자기 자신"", ""classes"": [""Dial"", ""Gauge""], ""text"": ""{\""steps\"":[1]}"" },
  { ""requirementId"": ""FR-A-002"", ""module"": ""A"", ""title"": ""둘 다 겹침"", ""classes"": [""Dial"", ""Gauge""], ""text"": ""{\""steps\"":[2]}"" },
  { ""requirementId"": ""FR-A-002"", ""module"": ""A"", ""title"": ""같은 요구사항 두 번째"", ""classes"": [""Dial"", ""Gauge""], ""text"": ""{\""steps\"":[22]}"" },
  { ""requirementId"": ""FR-B-001"", ""module"": ""B"", ""title"": ""하나 겹침"", ""classes"": [""Dial""], ""text"": ""{\""steps\"":[3]}"" },
  { ""requirementId"": ""FR-B-002"", ""module"": ""B"", ""title"": ""안 겹침"", ""classes"": [""Lamp""], ""text"": ""{\""steps\"":[4]}"" }
]";

        static ExamplePool Pool() => ExamplePool.FromJson(Json.Parse(PoolJson));

        [Test]
        public void 같은_요구사항은_빼고_겹치는_클래스가_많은_순으로_요구사항당_하나씩_고른다()
        {
            var picked = Pool().Select("FR-A-001", "A", new[] { "Dial", "Gauge" });
            Assert.That(picked.Select(e => e.Title), Is.EqualTo(new[] { "둘 다 겹침", "하나 겹침" }));
        }

        [Test]
        public void 겹치는_클래스가_없으면_고르지_않는다()
        {
            Assert.That(Pool().Select("FR-C-001", "C", new[] { "Bulb" }), Is.Empty);
            Assert.That(Pool().Select("FR-C-001", "C", new string[0]), Is.Empty);
        }

        [Test]
        public void 예시가_있으면_TC_단위_2단계_프롬프트에_참고_절로_들어간다()
        {
            var req = new RequirementInput { Id = "FR-A-001", RowText = "FR-A-001 다이얼", Examples = ExamplePool.Format(Pool().Select("FR-A-001", "A", new[] { "Dial" })) };
            var p = PromptBuilder.BuildStage2Case(req, "{}", 0, "제목", "## Dial", null, true);
            Assert.That(p.User, Does.Contain("## 참고: 같은 클래스를 쓰는 검증된 case"));
            Assert.That(p.User, Does.Contain("- FR-A-002 \"둘 다 겹침\": {\"steps\":[2]}"));
            Assert.That(p.User, Does.Not.Contain("자기 자신"));
            var none = PromptBuilder.BuildStage2Case(new RequirementInput { Id = "FR-A-001", RowText = "x" }, "{}", 0, "제목", "## Dial", null, true);
            Assert.That(none.User, Does.Not.Contain("## 참고:"));
        }
    }
}
