using NUnit.Framework;
using Testing.Shared.Asserts;

namespace Testing.Shared.Tests
{
    [TestFixture]
    public class CheckTests
    {
        [Test]
        public void Approx_허용오차_안이면_통과한다()
        {
            Check.Approx(1.00005f, 1f);
        }

        [Test]
        public void Approx_허용오차_경계값은_통과한다()
        {
            Check.Approx(1.5f, 1f, 0.5f);   // 2진수로 정확히 표현되는 값이라 경계가 흔들리지 않는다
        }

        [Test]
        public void Approx_허용오차를_벗어나면_실패한다()
        {
            Assert.Throws<AssertionException>(() => Check.Approx(1.001f, 1f));
        }

        [Test]
        public void Approx_메시지를_붙이면_실패_메시지에_들어간다()
        {
            var ex = Assert.Throws<AssertionException>(() => Check.Approx(2f, 1f, Tolerance.Tight, "남은시간"));

            Assert.That(ex.Message, Does.Contain("남은시간"));
        }

        [Test]
        public void Approx_Tight_는_Default_보다_엄격하다()
        {
            Assert.Throws<AssertionException>(() => Check.Approx(1.00005f, 1f, Tolerance.Tight));
            Check.Approx(1.00005f, 1f, Tolerance.Default);
        }

        [Test]
        public void Approx_Loose_는_소수_둘째_자리_차이를_허용한다()
        {
            Check.Approx(141.119f, 141.12f, Tolerance.Loose);
        }

        [Test]
        public void InRange_양_끝을_포함한다()
        {
            Check.InRange(0f, 0f, 1f);
            Check.InRange(1f, 0f, 1f);
        }

        [Test]
        public void InRange_범위_밖이면_실패한다()
        {
            Assert.Throws<AssertionException>(() => Check.InRange(1.01f, 0f, 1f));
        }

        [Test]
        public void Tolerance_상수는_Tight_Default_Loose_순서로_커진다()
        {
            Assert.That(Tolerance.Tight, Is.LessThan(Tolerance.Default));
            Assert.That(Tolerance.Default, Is.LessThan(Tolerance.Loose));
        }
    }
}
