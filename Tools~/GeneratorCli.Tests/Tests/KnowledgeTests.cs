using System.Collections.Generic;
using NUnit.Framework;
using Testing.Shared.Generator;

namespace Testing.Shared.Generator.Tests
{
    /// <summary>참고 지식(PromptBuilder.Knowledge)을 시스템 프롬프트 맨 앞에 붙이는 동작.</summary>
    [TestFixture]
    public class KnowledgeTests
    {
        [TearDown]
        public void 되돌리기() { PromptBuilder.Knowledge = null; }

        [Test]
        public void 지식을_주지_않으면_시스템_프롬프트가_그대로다()
        {
            PromptBuilder.Knowledge = null;
            var req = new RequirementInput { Id = "FR-X-001", RowText = "행" };
            var s1 = PromptBuilder.BuildStage1(req, null).System;
            var s2 = PromptBuilder.BuildStage2(req, "{}", "목록", null).System;

            PromptBuilder.Knowledge = "   ";
            Assert.That(PromptBuilder.BuildStage1(req, null).System, Is.EqualTo(s1));
            Assert.That(PromptBuilder.BuildStage2(req, "{}", "목록", null).System, Is.EqualTo(s2));
        }

        [Test]
        public void 지식은_네_가지_프롬프트_모두의_맨_앞에_붙는다()
        {
            var req = new RequirementInput { Id = "FR-X-001", RowText = "행" };
            var reqs = new List<RequirementInput> { req };
            PromptBuilder.Knowledge = "## 참고 지식\n내용\n";

            var all = new[]
            {
                PromptBuilder.BuildStage1(req, null),
                PromptBuilder.BuildStage2(req, "{}", "목록", null),
                PromptBuilder.BuildStage1Group(reqs, null),
                PromptBuilder.BuildStage2Group(reqs, new List<string> { "{}" }, "목록", null),
            };
            foreach (var p in all) Assert.That(p.System, Does.StartWith("## 참고 지식\n내용\n\n---\n\n"));
        }

        [Test]
        public void 단계가_달라도_지식_부분은_글자_그대로_같다()
        {
            var req = new RequirementInput { Id = "FR-X-001", RowText = "행" };
            PromptBuilder.Knowledge = "## 참고 지식\n내용";
            var head = "## 참고 지식\n내용\n\n---\n\n";
            Assert.That(PromptBuilder.BuildStage1(req, null).System.Substring(0, head.Length), Is.EqualTo(head));
            Assert.That(PromptBuilder.BuildStage2(req, "{}", "목록", null).System.Substring(0, head.Length), Is.EqualTo(head));
        }
    }
}
