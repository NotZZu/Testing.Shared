using System.Collections.Generic;
using NUnit.Framework;
using Testing.Shared.Triage;

namespace Testing.Shared.Triage.Tests
{
    /// <summary>프롬프트 구성과 재시도 루프 시험. 모델은 정해진 응답을 돌려주는 가짜를 쓴다.</summary>
    [TestFixture]
    public class TriageRunnerTests
    {
        sealed class FakeModel : ITriageModel
        {
            readonly Queue<string> _responses;
            public readonly List<string> UserPrompts = new List<string>();
            public FakeModel(params string[] responses) { _responses = new Queue<string>(responses); }
            public string Complete(string system, string user)
            {
                UserPrompts.Add(user);
                return _responses.Count > 0 ? _responses.Dequeue() : "";
            }
        }

        static FailureInput Failure() => new FailureInput
        {
            FullName = "Demo.DialTests.Spin_AddsOne",
            Name = "Spin_AddsOne",
            Message = "Expected: 3\n  But was:  0",
            RequirementIds = new List<string> { "FR-DIAL-001" },
        };

        const string Good = "{ \"testName\": \"Demo.DialTests.Spin_AddsOne\", \"requirementIds\": [\"FR-DIAL-001\"], \"category\": \"defect\", \"confidence\": \"high\"," +
                            " \"summary\": \"Spin 호출 뒤 값이 갱신되지 않음\", \"evidence\": [\"But was: 0\"], \"suspectedCause\": \"추정: Spin 이 값을 갱신하지 않음\"," +
                            " \"duplicateOf\": [], \"action\": \"create\"," +
                            " \"issueDraft\": { \"issueType\": \"Bug\", \"priority\": \"High\", \"labels\": [\"auto-triage\"], \"description\": \"Spin 호출 뒤 값이 3 이어야 하는데 0 이다\" } }";

        static List<JiraCandidate> Candidates() => new List<JiraCandidate> { new JiraCandidate { Key = "HK-5", Summary = "다른 문제", Status = "To Do", Updated = "2026-11-01", Stage = 2 } };

        [Test]
        public void 프롬프트에_입력과_후보와_규칙이_들어간다()
        {
            var p = TriagePrompt.Build(Failure(), Candidates());
            Assert.That(p.User, Does.Contain("[시험] Demo.DialTests.Spin_AddsOne"));
            Assert.That(p.User, Does.Contain("FR-DIAL-001"));
            Assert.That(p.User, Does.Contain("HK-5 | 다른 문제"));
            Assert.That(p.System, Does.Contain("duplicateOf"));
            Assert.That(p.System, Does.Contain("글자 그대로"));
            Assert.That(TriagePrompt.Build(Failure(), null).User, Does.Contain("(없음)"));
        }

        [Test]
        public void 재시도_프롬프트에_직전_오류가_붙는다()
        {
            var p = TriagePrompt.Build(Failure(), null, "- $.category: 허용값이 아니다\n");
            Assert.That(p.User, Does.Contain("직전 출력의 검증 오류"));
            Assert.That(p.User, Does.Contain("$.category"));
        }

        [Test]
        public void 첫_시도에_통과하면_바로_돌려준다()
        {
            var model = new FakeModel(Good);
            var o = TriageRunner.Classify(Failure(), Candidates(), model);
            Assert.That(o.Result != null, Is.True, o.Reason);
            Assert.That(o.Attempts, Is.EqualTo(1));
            Assert.That(o.Result.Action, Is.EqualTo("create"));
            Assert.That(o.Json, Does.Contain("\"category\":\"defect\""));
        }

        [Test]
        public void 코드_펜스와_설명이_붙어도_JSON_을_꺼내_검증한다()
        {
            var o = TriageRunner.Classify(Failure(), null, new FakeModel("결과입니다\n```json\n" + Good + "\n```"));
            Assert.That(o.Result != null, Is.True, o.Reason);
        }

        [Test]
        public void 검증에_실패하면_오류를_붙여_다시_시키고_통과하면_멈춘다()
        {
            var bad = Good.Replace("But was: 0", "지어낸 인용 문구입니다");
            var model = new FakeModel(bad, Good);
            var o = TriageRunner.Classify(Failure(), Candidates(), model);
            Assert.That(o.Result != null, Is.True, o.Reason);
            Assert.That(o.Attempts, Is.EqualTo(2));
            Assert.That(model.UserPrompts[1], Does.Contain("입력 본문에 없는 문구"));
        }

        [Test]
        public void 세_번_모두_실패하면_분류_불가로_돌려준다()
        {
            var model = new FakeModel("JSON 아님", "{ 깨진", "{ \"testName\": 1 }");
            var o = TriageRunner.Classify(Failure(), null, model);
            Assert.That(o.Result == null, Is.True);
            Assert.That(o.Attempts, Is.EqualTo(3));
            Assert.That(o.Reason, Does.Contain("3회 시도"));
        }

        [Test]
        public void 후보에_없는_이슈_키를_지어내면_거부한다()
        {
            var made = Good.Replace("\"duplicateOf\": [], \"action\": \"create\",", "\"duplicateOf\": [\"HK-99\"], \"action\": \"comment\",");
            var o = TriageRunner.Classify(Failure(), Candidates(), new FakeModel(made), 1);
            Assert.That(o.Result == null, Is.True);
            Assert.That(o.Reason, Does.Contain("HK-99"));
        }
    }
}
