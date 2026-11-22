using System.Collections.Generic;
using NUnit.Framework;
using Testing.Shared.Triage;

namespace Testing.Shared.Triage.Tests
{
    /// <summary>
    /// 분류 JSON 검증기 시험. 입력 묶음에 없는 인용, 조회에 없는 이슈 키, 모순된 조치 같은
    /// 환각과 불일치를 막는지 본다. 시험 이름과 요구사항 ID 는 가상의 값이다.
    /// </summary>
    [TestFixture]
    public class TriageTests
    {
        const string Corpus = "Expected: 3\n  But was:  0\n   at Demo.DialTests.Spin_AddsOne () in DialTests.cs:line 21";

        static TriageContext Context() => new TriageContext
        {
            TestName = "Demo.DialTests.Spin_AddsOne",
            RequirementIds = new List<string> { "FR-DIAL-001", "FR-DIAL-002" },
            Corpus = Corpus,
            CandidateKeys = new List<string> { "HK-12", "HK-30" },
        };

        // 필드 하나만 바꿔 가며 시험하기 위한 기본 JSON. 치환 문자열은 그대로 JSON 조각이다.
        static string Doc(string category = "\"defect\"", string confidence = "\"high\"", string evidence = "[\"Expected: 3\", \"But was: 0\"]",
            string duplicateOf = "[]", string action = "\"create\"", string draft = null, string reqIds = "[\"FR-DIAL-001\"]", string testName = "\"Demo.DialTests.Spin_AddsOne\"")
        {
            if (draft == null && action == "\"create\"")
                draft = "{ \"issueType\": \"Bug\", \"priority\": \"High\", \"labels\": [\"auto-triage\", \"FR-DIAL-001\"], \"description\": \"Spin 호출 뒤 값이 3 이어야 하는데 0 이다\" }";
            return "{ \"testName\": " + testName + ", \"requirementIds\": " + reqIds + ", \"category\": " + category +
                   ", \"confidence\": " + confidence + ", \"summary\": \"Spin 호출 뒤 값이 갱신되지 않음\", \"evidence\": " + evidence +
                   ", \"suspectedCause\": \"Spin 이 값을 갱신하지 않는 것으로 추정\", \"duplicateOf\": " + duplicateOf +
                   ", \"action\": " + action + (draft != null ? ", \"issueDraft\": " + draft : "") + " }";
        }

        static ValidationResult Run(string json, out TriageResult result) =>
            TriageValidator.Validate(Json.Parse(json), Context(), out result);

        [Test]
        public void 올바른_결함_분류는_통과하고_모든_필드를_담는다()
        {
            var r = Run(Doc(), out var t);
            Assert.That(r.IsValid, Is.True, r.ToFeedback());
            Assert.That(t.Category, Is.EqualTo("defect"));
            Assert.That(t.Evidence, Has.Count.EqualTo(2));
            Assert.That(t.IssueDraft.IssueType, Is.EqualTo("Bug"));
            Assert.That(t.IssueDraft.Labels, Does.Contain("auto-triage"));
            Assert.That(t.NeedsHumanReview, Is.True, "새 이슈 제안은 사람 확인 대상이다");
        }

        [Test]
        public void 입력_본문에_없는_근거_인용은_환각으로_거부한다()
        {
            var r = Run(Doc(evidence: "[\"NullReferenceException at Dial.Spin\"]"), out var t);
            Assert.That(r.IsValid, Is.False);
            Assert.That(t, Is.Null);
            Assert.That(r.ToFeedback(), Does.Contain("입력 본문에 없는 문구"));
        }

        [Test]
        public void 공백_차이는_인용_비교에서_무시한다()
        {
            var r = Run(Doc(evidence: "[\"But  was:\\n0\"]"), out _);
            Assert.That(r.IsValid, Is.True, r.ToFeedback());
        }

        [Test]
        public void defect_는_근거가_하나_이상_있어야_한다()
        {
            var r = Run(Doc(evidence: "[]"), out _);
            Assert.That(r.IsValid, Is.False);
            Assert.That(r.ToFeedback(), Does.Contain("defect 이면 근거 인용이 1개 이상"));
        }

        [Test]
        public void defect_가_아니면_근거가_없어도_된다()
        {
            var r = Run(Doc(category: "\"environment\"", evidence: "[]", action: "\"skip\""), out var t);
            Assert.That(r.IsValid, Is.True, r.ToFeedback());
            Assert.That(t.NeedsHumanReview, Is.False);
        }

        [Test]
        public void 조회_결과에_없는_이슈_키는_지어낸_것으로_거부한다()
        {
            var r = Run(Doc(duplicateOf: "[\"HK-999\"]", action: "\"comment\""), out _);
            Assert.That(r.IsValid, Is.False);
            Assert.That(r.ToFeedback(), Does.Contain("조회 결과에 없는 이슈 키"));
            Assert.That(r.ToFeedback(), Does.Contain("HK-999"));
        }

        [Test]
        public void create_와_중복_표시를_함께_쓰면_모순이다()
        {
            var r = Run(Doc(duplicateOf: "[\"HK-12\"]"), out _);
            Assert.That(r.IsValid, Is.False);
            Assert.That(r.ToFeedback(), Does.Contain("모순"));
        }

        [Test]
        public void comment_는_대상_이슈가_있어야_하고_있으면_통과한다()
        {
            Assert.That(Run(Doc(action: "\"comment\""), out _).ToFeedback(), Does.Contain("기존 이슈가 필요"));
            var ok = Run(Doc(category: "\"known\"", duplicateOf: "[\"HK-12\"]", action: "\"comment\""), out var t);
            Assert.That(ok.IsValid, Is.True, ok.ToFeedback());
            Assert.That(t.DuplicateOf, Is.EquivalentTo(new[] { "HK-12" }));
        }

        [Test]
        public void create_는_issueDraft_가_필수이고_다른_조치에서는_금지다()
        {
            var noDraft = Doc();
            noDraft = noDraft.Replace(noDraft.Substring(noDraft.IndexOf(", \"issueDraft\"")), " }");
            var nd = Run(noDraft, out _).ToFeedback();
            Assert.That(nd, Does.Contain("issueDraft"));
            Assert.That(nd, Does.Contain("필수"));

            var extra = Run(Doc(action: "\"skip\"", draft: "{ \"issueType\": \"Bug\", \"priority\": \"High\", \"labels\": [], \"description\": \"쓰면 안 되는 초안이다\" }"), out _);
            Assert.That(extra.ToFeedback(), Does.Contain("create 일 때만"));
        }

        [Test]
        public void issueDraft_의_형식과_라벨_공백을_검사한다()
        {
            var r = Run(Doc(draft: "{ \"issueType\": \"Bug\", \"priority\": \"High\", \"labels\": [\"has space\"], \"description\": \"짧음\" }"), out _);
            var text = r.ToFeedback();
            Assert.That(text, Does.Contain("공백을 쓸 수 없다"));
            Assert.That(text, Does.Contain("description"));
        }

        [Test]
        public void 허용되지_않은_열거값과_모르는_키를_거부한다()
        {
            var r = Run(Doc(category: "\"bug\"", confidence: "\"certain\"", action: "\"delete\""), out _);
            var text = r.ToFeedback();
            Assert.That(text, Does.Contain("$.category"));
            Assert.That(text, Does.Contain("$.confidence"));
            Assert.That(text, Does.Contain("$.action"));

            var extra = Doc(category: "\"environment\"", evidence: "[]", action: "\"skip\"").Replace("\"action\":", "\"jiraKey\": \"HK-1\", \"action\":");
            Assert.That(Run(extra, out _).ToFeedback(), Does.Contain("허용되지 않는 키"));
        }

        [Test]
        public void 입력에_연결되지_않은_요구사항과_다른_시험_이름을_거부한다()
        {
            var r = Run(Doc(reqIds: "[\"FR-OTHER-009\"]", testName: "\"Demo.OtherTests.X\""), out _);
            var text = r.ToFeedback();
            Assert.That(text, Does.Contain("입력에 연결되지 않은 요구사항"));
            Assert.That(text, Does.Contain("요청한 시험"));
        }

        [Test]
        public void 확신이_낮거나_판단_불가는_사람_확인_대상이다()
        {
            var low = Run(Doc(category: "\"flaky\"", confidence: "\"low\"", evidence: "[]", action: "\"skip\""), out var a);
            Assert.That(low.IsValid, Is.True, low.ToFeedback());
            Assert.That(a.NeedsHumanReview, Is.True);

            var unk = Run(Doc(category: "\"unknown\"", evidence: "[]", action: "\"skip\""), out var b);
            Assert.That(unk.IsValid, Is.True, unk.ToFeedback());
            Assert.That(b.NeedsHumanReview, Is.True);
        }

        [Test]
        public void 모델_응답의_코드_펜스와_설명을_걷어_내고_검증할_수_있다()
        {
            var response = "분류 결과입니다.\n```json\n" + Doc(category: "\"environment\"", evidence: "[]", action: "\"skip\"") + "\n```";
            var json = Json.ExtractObject(response);
            var r = TriageValidator.Validate(Json.Parse(json), Context(), out var t);
            Assert.That(r.IsValid, Is.True, r.ToFeedback());
            Assert.That(t.Action, Is.EqualTo("skip"));
        }

        [Test]
        public void 객체가_아닌_응답은_바로_거부한다()
        {
            var r = TriageValidator.Validate(Json.Parse("[1]"), Context(), out var t);
            Assert.That(r.IsValid, Is.False);
            Assert.That(t, Is.Null);
        }
    }
}
