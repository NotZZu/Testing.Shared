using System;
using NUnit.Framework;
using Testing.Shared.Fakes;

namespace Testing.Shared.Tests
{
    [TestFixture]
    public class ScriptedSequenceTests
    {
        [Test]
        public void Next_넣은_순서대로_돌려준다()
        {
            var seq = new ScriptedSequence<int>().Enqueue(3, 1, 2);

            Assert.That(seq.Next(), Is.EqualTo(3));
            Assert.That(seq.Next(), Is.EqualTo(1));
            Assert.That(seq.Next(), Is.EqualTo(2));
        }

        [Test]
        public void Next_값이_바닥나면_마지막_값을_반복한다()
        {
            var seq = new ScriptedSequence<int>().Enqueue(7, 9);
            seq.Next();
            seq.Next();

            Assert.That(seq.Next(), Is.EqualTo(9));
            Assert.That(seq.Next(), Is.EqualTo(9));
        }

        [Test]
        public void Next_아무것도_넣지_않으면_초기값을_돌려준다()
        {
            Assert.That(new ScriptedSequence<float>().Next(), Is.EqualTo(0f));
            Assert.That(new ScriptedSequence<float>(0.5f).Next(), Is.EqualTo(0.5f));
        }

        [Test]
        public void Remaining_소비한_만큼_줄어든다()
        {
            var seq = new ScriptedSequence<int>().Enqueue(1, 2, 3);
            seq.Next();

            Assert.That(seq.Remaining, Is.EqualTo(2));
        }

        [Test]
        public void RepeatedCount_큐가_비어서_반복한_횟수만_센다()
        {
            var seq = new ScriptedSequence<int>().Enqueue(1);
            seq.Next();
            seq.Next();
            seq.Next();

            Assert.That(seq.RepeatedCount, Is.EqualTo(2));
        }

        [Test]
        public void Enqueue_나중에_더_넣으면_이어서_나온다()
        {
            var seq = new ScriptedSequence<int>().Enqueue(1);
            seq.Next();
            seq.Enqueue(5);

            Assert.That(seq.Next(), Is.EqualTo(5));
        }

        [Test]
        public void Enqueue_null_배열은_예외이다()
        {
            Assert.Throws<ArgumentNullException>(() => new ScriptedSequence<int>().Enqueue(null));
        }
    }
}
