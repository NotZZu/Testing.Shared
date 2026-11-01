using System;
using NUnit.Framework;
using Testing.Shared.Asserts;
using Testing.Shared.Fakes;

namespace Testing.Shared.Tests
{
    [TestFixture]
    public class VirtualClockTests
    {
        [Test]
        public void Advance_흐른_시간이_누적된다()
        {
            var clock = new VirtualClock();
            clock.Advance(1.5f);
            clock.Advance(2f);

            Assert.That(clock.Now, Is.EqualTo(3.5).Within(1e-9));
        }

        [Test]
        public void Advance_음수는_예외이다()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new VirtualClock().Advance(-0.1f));
        }

        [Test]
        public void RunFor_나누어떨어지면_정확히_그_횟수만_호출한다()
        {
            var calls = 0;
            var count = new VirtualClock().RunFor(49f, 1f, dt => calls++);

            Assert.That(calls, Is.EqualTo(49));
            Assert.That(count, Is.EqualTo(49));
        }

        [Test]
        public void RunFor_나머지_시간은_마지막에_한_번_더_호출한다()
        {
            var deltas = new System.Collections.Generic.List<float>();
            new VirtualClock().RunFor(2.5f, 1f, dt => deltas.Add(dt));

            Assert.That(deltas.Count, Is.EqualTo(3));
            Check.Approx(deltas[2], 0.5f, Tolerance.Tight);
        }

        [Test]
        public void RunFor_호출된_델타의_합이_요청한_총_시간과_같다()
        {
            var sum = 0f;
            new VirtualClock().RunFor(10f, 0.1f, dt => sum += dt);

            Check.Approx(sum, 10f, Tolerance.Default);
        }

        [Test]
        public void RunFor_끝나면_Now_가_총_시간만큼_앞서_있다()
        {
            var clock = new VirtualClock();
            clock.RunFor(7.25f, 0.5f, dt => { });

            Assert.That(clock.Now, Is.EqualTo(7.25).Within(1e-6));
        }

        [Test]
        public void RunFor_총_시간이_0이면_한_번도_호출하지_않는다()
        {
            var calls = 0;
            new VirtualClock().RunFor(0f, 1f, dt => calls++);

            Assert.That(calls, Is.EqualTo(0));
        }

        [Test]
        public void RunFor_간격이_0_이하이면_예외이다()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new VirtualClock().RunFor(1f, 0f, dt => { }));
        }

        [Test]
        public void RunFor_콜백이_null_이면_예외이다()
        {
            Assert.Throws<ArgumentNullException>(() => new VirtualClock().RunFor(1f, 1f, null));
        }
    }
}
