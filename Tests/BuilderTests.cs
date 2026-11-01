using System;
using NUnit.Framework;
using Testing.Shared.Builders;

namespace Testing.Shared.Tests
{
    [TestFixture]
    public class BuilderTests
    {
        private sealed class Item
        {
            public string Name;
            public int Count;
        }

        private sealed class ItemBuilder : Builder<ItemBuilder, Item>
        {
            public string Name = "기본";
            public int Count = 1;

            protected override Item Create() => new Item { Name = Name, Count = Count };
        }

        [Test]
        public void Build_아무것도_바꾸지_않으면_기본값으로_만든다()
        {
            var item = new ItemBuilder().Build();

            Assert.That(item.Name, Is.EqualTo("기본"));
            Assert.That(item.Count, Is.EqualTo(1));
        }

        [Test]
        public void With_바꾼_값만_달라지고_나머지는_기본값을_유지한다()
        {
            var item = new ItemBuilder().With(b => b.Count = 5).Build();

            Assert.That(item.Count, Is.EqualTo(5));
            Assert.That(item.Name, Is.EqualTo("기본"));
        }

        [Test]
        public void With_같은_빌더를_돌려주므로_이어서_쓸_수_있다()
        {
            var builder = new ItemBuilder();

            Assert.That(builder.With(b => b.Count = 2), Is.SameAs(builder));
        }

        [Test]
        public void Build_호출할_때마다_새_객체를_만든다()
        {
            var builder = new ItemBuilder();

            Assert.That(builder.Build(), Is.Not.SameAs(builder.Build()));
        }

        [Test]
        public void BuildMany_순번을_받아_값을_바꿔_가며_만든다()
        {
            var items = new ItemBuilder().BuildMany(3, (b, i) => b.Count = i + 10);

            Assert.That(items.Count, Is.EqualTo(3));
            Assert.That(items[0].Count, Is.EqualTo(10));
            Assert.That(items[2].Count, Is.EqualTo(12));
        }

        [Test]
        public void BuildMany_0개를_요청하면_빈_목록이다()
        {
            Assert.That(new ItemBuilder().BuildMany(0), Is.Empty);
        }

        [Test]
        public void BuildMany_음수_개수는_예외이다()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new ItemBuilder().BuildMany(-1));
        }

        [Test]
        public void With_null_이면_예외이다()
        {
            Assert.Throws<ArgumentNullException>(() => new ItemBuilder().With(null));
        }
    }
}
