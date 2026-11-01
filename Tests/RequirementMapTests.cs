using System.Linq;
using NUnit.Framework;
using Testing.Shared.Traceability;

namespace Testing.Shared.Tests
{
    [TestFixture]
    public class RequirementMapTests
    {
        // 추적표가 읽어 갈 견본. 추상 클래스라서 NUnit 이 실제 테스트로 실행하지 않는다.
        private abstract class SampleSingle
        {
            [Test, Requirement("FR-A-001"), Tc("A-001")]
            public void One() { }
        }

        private abstract class SampleMultiple
        {
            [Test, Requirement("FR-B-001"), Requirement("FR-B-002"), Tc("B-001")]
            public void Two() { }

            [Test]
            public void NoTag() { }

            [Requirement("FR-B-003")]
            public void NotATest() { }
        }

        [Requirement("FR-C-000")]
        private abstract class SampleClassLevel
        {
            [Test, Tc("C-001")]
            public void Inherits() { }
        }

        private static System.Collections.Generic.List<TestTrace> Scan(string fixture)
        {
            return RequirementMap.Scan(typeof(RequirementMapTests).Assembly).Where(t => t.Fixture == fixture).ToList();
        }

        [Test]
        public void Scan_요구사항과_TC_ID_를_메서드에_연결한다()
        {
            var traces = Scan(nameof(SampleSingle));

            Assert.That(traces.Count, Is.EqualTo(1));
            Assert.That(traces[0].RequirementId, Is.EqualTo("FR-A-001"));
            Assert.That(traces[0].TcId, Is.EqualTo("A-001"));
            Assert.That(traces[0].Method, Is.EqualTo("One"));
        }

        [Test]
        public void Scan_요구사항을_여러_개_붙이면_행이_그_수만큼_생긴다()
        {
            var traces = Scan(nameof(SampleMultiple)).Where(t => t.Method == "Two").ToList();

            Assert.That(traces.Select(t => t.RequirementId), Is.EquivalentTo(new[] { "FR-B-001", "FR-B-002" }));
        }

        [Test]
        public void Scan_요구사항_태그가_없는_테스트는_제외한다()
        {
            Assert.That(Scan(nameof(SampleMultiple)).Any(t => t.Method == "NoTag"), Is.False);
        }

        [Test]
        public void Scan_테스트가_아닌_메서드는_태그가_있어도_제외한다()
        {
            Assert.That(Scan(nameof(SampleMultiple)).Any(t => t.Method == "NotATest"), Is.False);
        }

        [Test]
        public void Scan_클래스에_붙인_요구사항은_모든_테스트에_적용된다()
        {
            var traces = Scan(nameof(SampleClassLevel));

            Assert.That(traces.Count, Is.EqualTo(1));
            Assert.That(traces[0].RequirementId, Is.EqualTo("FR-C-000"));
        }

        [Test]
        public void ByRequirement_요구사항_ID_로_테스트를_모아_준다()
        {
            var lookup = RequirementMap.ByRequirement(Scan(nameof(SampleMultiple)));

            Assert.That(lookup["FR-B-002"].Single().Method, Is.EqualTo("Two"));
            Assert.That(lookup["FR-없음"], Is.Empty);
        }

        [Test]
        public void Requirement_NUnit_Category_로도_동작한다()
        {
            var attr = new RequirementAttribute("FR-X-001");

            Assert.That(attr, Is.InstanceOf<NUnit.Framework.CategoryAttribute>());
            Assert.That(attr.Id, Is.EqualTo("FR-X-001"));
        }

        [Test]
        public void Requirement_Category_이름에는_NUnit_이_금지한_문자가_없다()
        {
            var attr = new RequirementAttribute("FR-ORDER-006");

            Assert.That(attr.Name, Is.EqualTo("FR_ORDER_006"));
            Assert.That(attr.Name.IndexOfAny(new[] { ',', '!', '+', '-' }), Is.EqualTo(-1));
            Assert.That(attr.Id, Is.EqualTo("FR-ORDER-006"));   // 원래 ID 는 그대로 남는다
        }

        [Test]
        public void ToCategoryName_금지_문자를_모두_바꾼다()
        {
            Assert.That(RequirementAttribute.ToCategoryName(" A-B,C!D+E "), Is.EqualTo("A_B_C_D_E"));
        }

        [Test]
        public void Tc_NUnit_Property_TC_로_저장된다()
        {
            var attr = new TcAttribute("X-001");

            Assert.That(attr, Is.InstanceOf<NUnit.Framework.PropertyAttribute>());
            Assert.That(attr.Properties.Get("TC"), Is.EqualTo("X-001"));
        }
    }
}
