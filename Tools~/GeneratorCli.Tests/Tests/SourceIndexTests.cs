using System.Collections.Generic;
using NUnit.Framework;
using Testing.Shared.Generator;

namespace Testing.Shared.Generator.Tests
{
    [TestFixture]
    public class SourceIndexTests
    {
        const string Station = @"
namespace Game
{
    public abstract class Station : MonoBehaviour
    {
        [SerializeField] private Transform _placePoint;
        public Carryable Held { get; private set; }

        public virtual bool CanAccept(Carryable item) => item != null;

        public bool TryPlace(Carryable item)
        {
            if (Held != null || !CanAccept(item)) return false;   // 이미 들고 있으면 { 거부 }
            Held = item;
            return true;
        }
    }
}";

        const string Cutting = @"
namespace Game
{
    /// <summary>도마.</summary>
    public class CuttingStation : Station
    {
        [Tooltip(""초"")]
        [SerializeField] private float _chopSeconds = 2.5f;
        private float _progress;
        public float Progress => _progress;

        public override bool CanAccept(Carryable item)
        {
            return item is IngredientItem ing && ing.State == ProcessState.Raw;
        }

        public void OnWorkHeld(float deltaSeconds)
        {
            if (Held == null) return;
            var label = ""}"";
            _progress += deltaSeconds / _chopSeconds;
            if (_progress >= 1f) Finish();
        }

        private void Finish()
        {
            _progress = 0f;
        }

        private void Unused() { }
    }
}";

        static SourceIndex Index()
        {
            var s = new SourceIndex();
            s.AddFile(Station);
            s.AddFile(Cutting);
            return s;
        }

        [Test]
        public void 메서드_본문을_중첩_괄호와_문자열_속_괄호까지_통째로_뽑는다()
        {
            var src = Index().MethodSources("CuttingStation", "OnWorkHeld");
            Assert.That(src.Count, Is.EqualTo(1));
            Assert.That(src[0], Does.StartWith("public void OnWorkHeld(float deltaSeconds)"));
            Assert.That(src[0], Does.Contain("if (_progress >= 1f) Finish();"));
            Assert.That(src[0].TrimEnd(), Does.EndWith("}"));
            Assert.That(src[0], Does.Not.Contain("private void Finish"));
        }

        [Test]
        public void 클래스에_없으면_기본_클래스에서_찾고_식_본문_메서드도_뽑는다()
        {
            var place = Index().MethodSources("CuttingStation", "TryPlace");
            Assert.That(place.Count, Is.EqualTo(1));
            Assert.That(place[0], Does.Contain("Held = item;"));
            var accept = Index().MethodSources("Station", "CanAccept");
            Assert.That(accept[0], Is.EqualTo("public virtual bool CanAccept(Carryable item) => item != null;"));
        }

        [Test]
        public void 줄바꿈이_CRLF_인_파일에서도_필드와_메서드를_뽑는다()
        {
            var s = new SourceIndex();
            s.AddFile(Station.Replace("\r\n", "\n").Replace("\n", "\r\n"));
            s.AddFile(Cutting.Replace("\r\n", "\n").Replace("\n", "\r\n"));
            Assert.That(s.FieldLines("CuttingStation"), Has.Some.Contains("_chopSeconds = 2.5f;"));
            Assert.That(s.MethodSources("CuttingStation", "OnWorkHeld").Count, Is.EqualTo(1));
        }

        [Test]
        public void 호출문은_선언으로_잡지_않는다()
        {
            Assert.That(Index().MethodSources("CuttingStation", "Finish").Count, Is.EqualTo(1));
            Assert.That(Index().MethodSources("CuttingStation", "Nope").Count, Is.EqualTo(0));
        }

        [Test]
        public void 필드_선언은_초기값과_함께_뽑고_프로퍼티와_메서드는_뺀다()
        {
            var lines = Index().FieldLines("CuttingStation");
            Assert.That(lines, Has.Some.Contains("_chopSeconds = 2.5f;"));
            Assert.That(lines, Has.Some.Contains("private float _progress;"));
            Assert.That(lines, Has.Some.Contains("_placePoint;  // Station"));
            Assert.That(lines, Has.None.Contains("Progress =>"));
            Assert.That(lines, Has.None.Contains("Held"));
            Assert.That(lines, Has.None.Contains("CanAccept"));
        }

        [Test]
        public void 발췌는_진입점과_그_본문이_부르는_같은_클래스_메서드를_한_단계_붙인다()
        {
            var text = Index().Excerpt(new[] { "CuttingStation.OnWorkHeld" }, 5000);
            Assert.That(text, Does.Contain("// CuttingStation 필드"));
            Assert.That(text, Does.Contain("public void OnWorkHeld"));
            Assert.That(text, Does.Contain("private void Finish()"));
            Assert.That(text, Does.Not.Contain("Unused"));
        }

        [Test]
        public void 발췌는_글자_수_한도를_넘지_않고_모르는_클래스는_빈_문자열이다()
        {
            var text = Index().Excerpt(new[] { "CuttingStation.OnWorkHeld" }, 400);
            Assert.That(text.Length, Is.LessThanOrEqualTo(400));
            Assert.That(Index().Excerpt(new[] { "Nope.Run" }, 5000), Is.EqualTo(""));
        }

        [Test]
        public void 발췌가_있으면_2단계_프롬프트에_구현_코드_절이_들어간다()
        {
            var req = new RequirementInput { Id = "FR-X-001", RowText = "FR-X-001 행", SpecContext = "본문", SourceExcerpt = "public void Run() { }" };
            var p = PromptBuilder.BuildStage2Case(req, "{}", 0, "t", "cat", null, true, true, true, false, null);
            Assert.That(p.User, Does.Contain("## 진입점 구현 코드(게임 소스 발췌)"));
            Assert.That(p.User, Does.Contain("```csharp\npublic void Run() { }\n```"));
            req.SourceExcerpt = null;
            Assert.That(PromptBuilder.BuildStage2Case(req, "{}", 0, "t", "cat", null, true, true, true, false, null).User, Does.Not.Contain("진입점 구현 코드"));
        }
    }
}
