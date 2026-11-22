using System;
using System.Collections.Generic;
using NUnit.Framework;
using Testing.Shared.Triage;

namespace Testing.Shared.Triage.Tests
{
    /// <summary>중복 확인 JQL 생성, Jira 응답 읽기, 단계별 조회, 검토 보고서 시험. 이슈 키와 이름은 가상의 값이다.</summary>
    [TestFixture]
    public class DuplicateAndReportTests
    {
        static FailureInput Failure(string message = "Expected: 3\n  But was:  0") => new FailureInput
        {
            FullName = "Demo.DialTests.Spin_AddsOne",
            Name = "Spin_AddsOne",
            Tc = "DIAL-001",
            Message = message,
            RequirementIds = new List<string> { "FR-DIAL-001" },
        };

        const string OneIssue = @"{ ""issues"": [ { ""key"": ""HK-12"", ""fields"": { ""summary"": ""Spin 후 값 0"", ""status"": { ""name"": ""진행 중"" }, ""labels"": [""FR-DIAL-001""], ""updated"": ""2026-11-01T10:00:00.000+0900"" } } ] }";
        const string NoIssue = @"{ ""issues"": [] }";

        [Test]
        public void 세_단계_JQL_은_프로젝트와_기간_조건을_담는다()
        {
            Assert.That(DuplicateQueries.ByRequirement("HK", "FR-DIAL-001"), Is.EqualTo("project = HK AND labels = \"FR-DIAL-001\" AND statusCategory != Done"));
            Assert.That(DuplicateQueries.ByTestName("HK", "Spin_AddsOne"), Is.EqualTo("project = HK AND text ~ \"Spin_AddsOne\" AND updated >= -180d"));
            Assert.That(DuplicateQueries.BySymptom("HK", "Expected: 3\n But was: 0"), Is.EqualTo("project = HK AND text ~ \"Expected 3\" AND updated >= -180d"));
        }

        [Test]
        public void 조회_특수문자는_공백으로_바꾸고_긴_핵심어는_자른다()
        {
            Assert.That(DuplicateQueries.KeywordFrom("  \n(a+b) \"quote\" [x]*  \n"), Is.EqualTo("a b quote x"));
            Assert.That(DuplicateQueries.KeywordFrom(new string('가', 200)).Length, Is.EqualTo(DuplicateQueries.MaxKeywordLength));
            Assert.That(DuplicateQueries.KeywordFrom("  "), Is.Null);
            Assert.That(DuplicateQueries.ByRequirement("HK", ""), Is.Null);
        }

        [Test]
        public void 잘못된_프로젝트_키는_거부한다()
        {
            Assert.Throws<ArgumentException>(() => DuplicateQueries.ByTestName("HK OR 1=1", "x"));
            Assert.Throws<ArgumentException>(() => DuplicateQueries.ByTestName("", "x"));
        }

        [Test]
        public void Jira_응답에서_후보를_읽는다()
        {
            var list = JiraSearchParser.Parse(OneIssue, 1);
            Assert.That(list.Count, Is.EqualTo(1));
            Assert.That(list[0].Key, Is.EqualTo("HK-12"));
            Assert.That(list[0].Status, Is.EqualTo("진행 중"));
            Assert.That(list[0].Labels, Is.EquivalentTo(new[] { "FR-DIAL-001" }));
            Assert.Throws<TriageInputException>(() => JiraSearchParser.Parse("{ }", 1));
            Assert.Throws<TriageInputException>(() => JiraSearchParser.Parse("not json", 1));
        }

        [Test]
        public void 앞_단계에서_후보가_나오면_다음_단계는_조회하지_않는다()
        {
            var asked = new List<string>();
            var r = DuplicateLookup.Find(Failure(), "HK", q => { asked.Add(q); return OneIssue; });
            Assert.That(r.Keys(), Is.EquivalentTo(new[] { "HK-12" }));
            Assert.That(asked.Count, Is.EqualTo(1));
            Assert.That(r.Candidates[0].Stage, Is.EqualTo(1));
        }

        [Test]
        public void 결과가_없으면_다음_단계로_넘어가고_모든_조회를_기록한다()
        {
            var asked = new List<string>();
            var r = DuplicateLookup.Find(Failure(), "HK", q =>
            {
                asked.Add(q);
                return q.Contains("Spin_AddsOne") ? OneIssue : NoIssue;
            });
            Assert.That(asked.Count, Is.EqualTo(2));
            Assert.That(r.Candidates[0].Stage, Is.EqualTo(2));
            Assert.That(r.ExecutedQueries.Count, Is.EqualTo(2));
            Assert.That(r.Error, Is.EqualTo(""));
        }

        [Test]
        public void 모든_단계에서_없으면_빈_결과다()
        {
            var r = DuplicateLookup.Find(Failure(), "HK", q => NoIssue);
            Assert.That(r.Candidates.Count, Is.EqualTo(0));
            Assert.That(r.ExecutedQueries.Count, Is.EqualTo(3));
        }

        [Test]
        public void 조회_응답이_깨지면_오류를_담고_멈춘다()
        {
            var r = DuplicateLookup.Find(Failure(), "HK", q => "garbage");
            Assert.That(r.Error, Does.Contain("조회 실패"));
            Assert.That(r.Candidates.Count, Is.EqualTo(0));
        }

        static TriageResult Classified(string action = "comment", string confidence = "high")
        {
            return new TriageResult
            {
                TestName = "Demo.DialTests.Spin_AddsOne",
                RequirementIds = new List<string> { "FR-DIAL-001" },
                Category = "defect",
                Confidence = confidence,
                Summary = "Spin 호출 뒤 값이 갱신되지 않음",
                Evidence = new List<string> { "But was: 0" },
                SuspectedCause = "추정: Spin 이 값을 갱신하지 않음",
                DuplicateOf = new List<string> { "HK-12" },
                Action = action,
            };
        }

        [Test]
        public void 검토_보고서에_요약과_분류_표와_중복_후보가_들어간다()
        {
            var extraction = new FailureExtraction { Total = 10, Passed = 7, Skipped = 1 };
            extraction.KnownDefects.Add(new FailureInput { FullName = "Demo.Known.Case", Tc = "ROUND-008" });
            var lookup = DuplicateLookup.Find(Failure(), "HK", q => OneIssue);
            var items = new List<ReviewItem>
            {
                new ReviewItem { Failure = Failure(), Lookup = lookup, Result = Classified() },
                new ReviewItem { Failure = new FailureInput { FullName = "Demo.Other.Broken" }, UnclassifiedReason = "3회 재시도 뒤에도 형식 검증 실패" },
            };

            var md = ReviewReport.Render(items, extraction);
            Assert.That(md, Does.Contain("# 실패 분류 검토 보고서"));
            Assert.That(md, Does.Contain("| 전체 시험 | 10 |"));
            Assert.That(md, Does.Contain("| 알려진 결함(분류 제외) | 1 |"));
            Assert.That(md, Does.Contain("| Demo.DialTests.Spin_AddsOne | FR-DIAL-001 | defect | high | comment | HK-12 | - |"));
            Assert.That(md, Does.Contain("| HK-12 | Spin 후 값 0 | 진행 중 |"));
            Assert.That(md, Does.Contain("Demo.Other.Broken"));
            Assert.That(md, Does.Contain("3회 재시도 뒤에도 형식 검증 실패"));
            Assert.That(md, Does.Contain("ROUND-008"));
        }

        [Test]
        public void 새_이슈_제안과_낮은_확신은_확인_필요로_표시한다()
        {
            var create = Classified("create");
            create.DuplicateOf.Clear();
            create.IssueDraft = new IssueDraft { IssueType = "Bug", Priority = "High", Labels = new List<string> { "auto-triage" }, Description = "설명 | 세로선\n줄바꿈" };
            var items = new List<ReviewItem>
            {
                new ReviewItem { Failure = Failure(), Result = create },
                new ReviewItem { Failure = Failure(), Result = Classified("skip", "low") },
            };

            var md = ReviewReport.Render(items, null);
            Assert.That(md, Does.Contain("| 사람 확인 우선 | 2 |"));
            Assert.That(md, Does.Contain("| create | "));
            Assert.That(md, Does.Contain("필요"));
            Assert.That(md, Does.Contain("설명 \\| 세로선 줄바꿈"));
        }
    }
}
