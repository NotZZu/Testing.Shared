using System;
using System.Collections.Generic;
using NUnit.Framework;
using Testing.Shared.Triage;

namespace Testing.Shared.Triage.Tests
{
    /// <summary>결과 XML 에서 Jira 반영까지의 흐름 시험. Jira 와 모델은 가짜를 쓰며, 쓰기 호출이 언제 일어나는지 본다.</summary>
    [TestFixture]
    public class TriagePipelineTests
    {
        const string Xml = @"<test-run><test-suite type=""Assembly"" name=""Demo.dll"">
  <test-suite type=""TestFixture"" name=""RoundTests""><properties><property name=""Category"" value=""FR_ROUND_001"" /></properties>
    <test-case name=""Timer_Ends"" fullname=""Demo.RoundTests.Timer_Ends"" result=""Failed"" duration=""0.1""><properties><property name=""TC"" value=""ROUND-008"" /></properties>
      <failure><message>Expected: 0
  But was:  5</message></failure></test-case>
    <test-case name=""Score_Resets"" fullname=""Demo.RoundTests.Score_Resets"" result=""Failed"" duration=""0.1""><properties><property name=""TC"" value=""ROUND-014"" /></properties>
      <failure><message>Expected: 0
  But was:  9</message></failure></test-case>
    <test-case name=""Ok"" fullname=""Demo.RoundTests.Ok"" result=""Passed"" duration=""0.1"" />
  </test-suite></test-suite></test-run>";

        sealed class FakeJira : IJiraGateway
        {
            public string SearchResult = @"{ ""issues"": [] }";
            public string DedupeResult = @"{ ""issues"": [] }";
            public List<string> IssueTypes = new List<string> { "Bug", "Task" };
            public bool FailSearch, FailCreate;
            public readonly List<string> Queries = new List<string>();
            public readonly List<string> Created = new List<string>();
            public readonly List<string> Comments = new List<string>();
            public List<string> LastLabels;
            public string LastType, LastDescription;

            public string Search(string jql)
            {
                Queries.Add(jql);
                if (FailSearch) return "깨진 응답";
                return jql.Contains("labels = \"triage-") ? DedupeResult : SearchResult;
            }
            public List<string> IssueTypeNames(string project) => IssueTypes;
            public string CreateIssue(string project, string issueType, string summary, string description, IList<string> labels, string priority)
            {
                if (FailCreate) throw new InvalidOperationException("Jira HTTP 400");
                LastType = issueType; LastDescription = description; LastLabels = new List<string>(labels);
                Created.Add(summary);
                return "HK-" + (100 + Created.Count);
            }
            public void AddComment(string key, string text) => Comments.Add(key + ": " + text);
            public string IssueUrl(string key) => "https://jira.example/browse/" + key;
        }

        sealed class FakeModel : ITriageModel
        {
            public string Template;
            public int Calls;
            public string Complete(string system, string user)
            {
                Calls++;
                // 입력 본문에서 시험 이름과 실제값 줄을 읽어 맞는 JSON 을 만든다.
                var name = user.Contains("Timer_Ends") ? "Demo.RoundTests.Timer_Ends" : "Demo.RoundTests.Score_Resets";
                var quote = user.Contains("Timer_Ends") ? "But was: 5" : "But was: 9";
                return Template.Replace("{NAME}", name).Replace("{QUOTE}", quote);
            }
        }

        static string Json(string confidence = "high", string action = "create", string duplicate = "[]", string category = "defect")
        {
            var draft = action == "create"
                ? ", \"issueDraft\": { \"issueType\": \"Bug\", \"priority\": \"High\", \"labels\": [\"round\"], \"description\": \"기대 결과와 실제 결과가 다르다\" }"
                : "";
            return "{ \"testName\": \"{NAME}\", \"requirementIds\": [\"FR-ROUND-001\"], \"category\": \"" + category + "\", \"confidence\": \"" + confidence + "\"," +
                   " \"summary\": \"라운드 시험 실패\", \"evidence\": [\"{QUOTE}\"], \"suspectedCause\": \"추정: 값 갱신 누락\"," +
                   " \"duplicateOf\": " + duplicate + ", \"action\": \"" + action + "\"" + draft + " }";
        }

        static PipelineOptions Options(bool create) => new PipelineOptions { Project = "HK", Create = create, ModelName = "fake-model", RunUrl = "https://ci.example/runs/1" };

        [Test]
        public void 기본은_조회와_분류만_하고_Jira_에_쓰지_않는다()
        {
            var jira = new FakeJira();
            var r = TriagePipeline.Run(Xml, Options(false), jira, new FakeModel { Template = Json() });
            Assert.That(r.Items.Count, Is.EqualTo(2));
            Assert.That(r.Items[0].Result != null, Is.True, r.Items[0].UnclassifiedReason);
            Assert.That(jira.Created.Count, Is.EqualTo(0));
            Assert.That(jira.Comments.Count, Is.EqualTo(0));
            Assert.That(r.Actions.Count, Is.EqualTo(0));
            Assert.That(jira.Queries.Count > 0, Is.True);
        }

        [Test]
        public void 생성을_켜면_새_이슈를_만들고_라벨과_설명을_붙인다()
        {
            var jira = new FakeJira();
            var r = TriagePipeline.Run(Xml, Options(true), jira, new FakeModel { Template = Json() });
            Assert.That(jira.Created.Count, Is.EqualTo(2));
            Assert.That(r.Actions[0].Type, Is.EqualTo("create"));
            Assert.That(r.Actions[0].Key, Is.EqualTo("HK-101"));
            Assert.That(r.Actions[0].Url, Does.Contain("HK-101"));
            Assert.That(jira.LastType, Is.EqualTo("Bug"));
            Assert.That(jira.LastLabels, Does.Contain("auto-triage"));
            Assert.That(jira.LastLabels, Does.Contain("FR-ROUND-001"));
            Assert.That(jira.LastLabels, Does.Contain("round"));
            Assert.That(jira.LastLabels.Exists(l => l.StartsWith("triage-")), Is.True);
            Assert.That(jira.LastDescription, Does.Contain("시험: Demo.RoundTests.Score_Resets"));
            Assert.That(jira.LastDescription, Does.Contain("TC: ROUND-014"));
            Assert.That(jira.LastDescription, Does.Contain("근거 인용: But was: 9"));
            Assert.That(jira.LastDescription, Does.Contain("fake-model"));
            Assert.That(jira.LastDescription, Does.Contain("https://ci.example/runs/1"));
        }

        [Test]
        public void 프로젝트에_Bug_유형이_없으면_Task_로_대신한다()
        {
            var jira = new FakeJira { IssueTypes = new List<string> { "Task", "Story" } };
            var r = TriagePipeline.Run(Xml, Options(true), jira, new FakeModel { Template = Json() });
            Assert.That(jira.LastType, Is.EqualTo("Task"));
            Assert.That(r.Actions[0].Note, Does.Contain("프로젝트에 없음"));
        }

        [Test]
        public void 같은_시험으로_이미_만든_이슈가_있으면_다시_만들지_않는다()
        {
            var jira = new FakeJira { DedupeResult = @"{ ""issues"": [ { ""key"": ""HK-7"", ""fields"": { ""summary"": ""이전에 만든 이슈"" } } ] }" };
            var r = TriagePipeline.Run(Xml, Options(true), jira, new FakeModel { Template = Json() });
            Assert.That(jira.Created.Count, Is.EqualTo(0));
            Assert.That(r.Actions[0].Type, Is.EqualTo("duplicate"));
            Assert.That(r.Actions[0].Key, Is.EqualTo("HK-7"));
        }

        [Test]
        public void 확신이_낮으면_보류하고_쓰지_않는다()
        {
            var jira = new FakeJira();
            var r = TriagePipeline.Run(Xml, Options(true), jira, new FakeModel { Template = Json("low") });
            Assert.That(jira.Created.Count, Is.EqualTo(0));
            Assert.That(r.Actions[0].Type, Is.EqualTo("hold"));
            Assert.That(r.Actions[0].Note, Does.Contain("확신 낮음"));
        }

        [Test]
        public void 중복_조회가_실패하면_보류한다()
        {
            var jira = new FakeJira { FailSearch = true };
            var r = TriagePipeline.Run(Xml, Options(true), jira, new FakeModel { Template = Json() });
            Assert.That(jira.Created.Count, Is.EqualTo(0));
            Assert.That(r.Actions[0].Type, Is.EqualTo("hold"));
            Assert.That(r.Actions[0].Note, Does.Contain("중복 조회 실패"));
        }

        [Test]
        public void 중복_후보가_있으면_코멘트만_단다()
        {
            var jira = new FakeJira { SearchResult = @"{ ""issues"": [ { ""key"": ""HK-5"", ""fields"": { ""summary"": ""같은 문제"" } } ] }" };
            var r = TriagePipeline.Run(Xml, Options(true), jira, new FakeModel { Template = Json("high", "comment", "[\"HK-5\"]") });
            Assert.That(jira.Created.Count, Is.EqualTo(0));
            Assert.That(jira.Comments.Count, Is.EqualTo(2));
            Assert.That(jira.Comments[0], Does.StartWith("HK-5: "));
            Assert.That(r.Actions[0].Type, Is.EqualTo("comment"));
        }

        [Test]
        public void skip_은_아무것도_하지_않는다()
        {
            var jira = new FakeJira();
            var r = TriagePipeline.Run(Xml, Options(true), jira, new FakeModel { Template = Json("high", "skip", "[]", "environment") });
            Assert.That(jira.Created.Count + jira.Comments.Count, Is.EqualTo(0));
            Assert.That(r.Actions[0].Type, Is.EqualTo("skip"));
        }

        [Test]
        public void 이슈_생성이_실패해도_멈추지_않고_오류로_기록한다()
        {
            var jira = new FakeJira { FailCreate = true };
            var r = TriagePipeline.Run(Xml, Options(true), jira, new FakeModel { Template = Json() });
            Assert.That(r.Actions.Count, Is.EqualTo(2));
            Assert.That(r.Actions[0].Type, Is.EqualTo("error"));
            Assert.That(r.Actions[0].Note, Does.Contain("400"));
        }

        [Test]
        public void 상한을_넘는_실패는_분류하지_않고_알린다()
        {
            var o = Options(false);
            o.Limit = 1;
            var model = new FakeModel { Template = Json() };
            var r = TriagePipeline.Run(Xml, o, new FakeJira(), model);
            Assert.That(r.Items.Count, Is.EqualTo(1));
            Assert.That(model.Calls, Is.EqualTo(1));
            Assert.That(r.Notes[0], Does.Contain("상한"));
        }

        [Test]
        public void 알려진_결함은_분류에서_뺀다()
        {
            var o = Options(false);
            o.KnownDefectKeys = new List<string> { "ROUND-008" };
            var r = TriagePipeline.Run(Xml, o, new FakeJira(), new FakeModel { Template = Json() });
            Assert.That(r.Items.Count, Is.EqualTo(1));
            Assert.That(r.Items[0].Failure.Tc, Is.EqualTo("ROUND-014"));
            Assert.That(r.Extraction.KnownDefects.Count, Is.EqualTo(1));
        }

        [Test]
        public void Jira_없이_돌리면_중복_조회_없이_분류만_하고_생성은_거부한다()
        {
            var r = TriagePipeline.Run(Xml, Options(false), null, new FakeModel { Template = Json() });
            Assert.That(r.Items[0].Lookup.Error, Does.Contain("Jira 접속 정보 없음"));
            Assert.That(r.Items[0].Result != null, Is.True);
            Assert.Throws<ArgumentException>(() => TriagePipeline.Run(Xml, Options(true), null, new FakeModel { Template = Json() }));
        }

        [Test]
        public void 한글_이슈_유형_이름에서도_버그와_작업을_찾는다()
        {
            var jira = new FakeJira { IssueTypes = new List<string> { "에픽", "스토리", "버그", "작업" } };
            var r = TriagePipeline.Run(Xml, Options(true), jira, new FakeModel { Template = Json() });
            Assert.That(jira.LastType, Is.EqualTo("버그"));
            Assert.That(r.Actions[0].Note.Contains("프로젝트에 없음"), Is.False);

            var jira2 = new FakeJira { IssueTypes = new List<string> { "에픽", "작업" } };
            TriagePipeline.Run(Xml, Options(true), jira2, new FakeModel { Template = Json() });
            Assert.That(jira2.LastType, Is.EqualTo("작업"));
        }

        [Test]
        public void 같은_시험_이름은_같은_중복_방지_라벨을_받는다()
        {
            Assert.That(TriagePipeline.DedupeLabel("A.B.C"), Is.EqualTo(TriagePipeline.DedupeLabel("A.B.C")));
            Assert.That(TriagePipeline.DedupeLabel("A.B.C") == TriagePipeline.DedupeLabel("A.B.D"), Is.False);
            Assert.That(TriagePipeline.DedupeLabel("A.B.C").StartsWith("triage-"), Is.True);
        }
    }
}
