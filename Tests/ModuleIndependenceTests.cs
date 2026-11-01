using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Testing.Shared.Tests
{
    /// <summary>
    /// 계획서의 조건 "모듈 간 직접 참조 금지, 게임 코드 참조 금지"를 소스와 asmdef 에서 확인하는 가드.
    /// 누군가 모듈에 다른 모듈이나 게임 어셈블리를 끌어오면 여기서 바로 실패한다.
    /// </summary>
    [TestFixture]
    public class ModuleIndependenceTests
    {
        private static readonly string[] Modules = { "Builders", "Asserts", "Fakes", "Traceability", "Report" };

        private static string PackageRoot([CallerFilePath] string thisFile = "")
        {
            return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile), ".."));
        }

        private static string AsmdefPath(string module)
        {
            return Path.Combine(PackageRoot(), module, "Testing.Shared." + module + ".asmdef");
        }

        private static List<string> AsmdefReferences(string module)
        {
            var text = File.ReadAllText(AsmdefPath(module));
            var block = Regex.Match(text, "\"references\"\\s*:\\s*\\[(.*?)\\]", RegexOptions.Singleline);
            Assert.That(block.Success, Is.True, module + " asmdef 에 references 항목이 없다");
            return Regex.Matches(block.Groups[1].Value, "\"([^\"]+)\"").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
        }

        private static IEnumerable<string> SourceFiles(string module)
        {
            return Directory.GetFiles(Path.Combine(PackageRoot(), module), "*.cs", SearchOption.AllDirectories);
        }

        [TestCase("Builders")]
        [TestCase("Asserts")]
        [TestCase("Fakes")]
        [TestCase("Traceability")]
        [TestCase("Report")]
        public void 모듈_asmdef_는_다른_어셈블리를_참조하지_않는다(string module)
        {
            Assert.That(AsmdefReferences(module), Is.Empty);
        }

        [TestCase("Builders")]
        [TestCase("Asserts")]
        [TestCase("Fakes")]
        [TestCase("Traceability")]
        [TestCase("Report")]
        public void 모듈_소스는_다른_Testing_Shared_모듈을_using_하지_않는다(string module)
        {
            var others = Modules.Where(m => m != module).Select(m => "Testing.Shared." + m).ToList();
            foreach (var file in SourceFiles(module))
            {
                var text = File.ReadAllText(file);
                foreach (var other in others)
                    Assert.That(text, Does.Not.Contain("using " + other), Path.GetFileName(file) + " 이(가) " + other + " 를 쓴다");
            }
        }

        [TestCase("Builders")]
        [TestCase("Asserts")]
        [TestCase("Fakes")]
        [TestCase("Traceability")]
        [TestCase("Report")]
        public void 모듈_소스는_게임_코드를_참조하지_않는다(string module)
        {
            foreach (var file in SourceFiles(module))
            {
                var text = File.ReadAllText(file);
                Assert.That(Regex.IsMatch(text, @"^\s*using\s+HellsKitchen", RegexOptions.Multiline), Is.False,
                    Path.GetFileName(file) + " 이(가) 게임 코드를 using 한다");
            }
        }

        [Test]
        public void 다섯_모듈_asmdef_가_모두_있다()
        {
            foreach (var module in Modules)
                Assert.That(File.Exists(AsmdefPath(module)), Is.True, module);
        }
    }
}
