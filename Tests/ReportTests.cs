using System.Linq;
using System.Text;
using NUnit.Framework;
using Testing.Shared.Report;

namespace Testing.Shared.Tests
{
    [TestFixture]
    public class ReportTests
    {
        // ───────────── 견본 XML 을 만드는 도우미 ─────────────

        private sealed class Spec
        {
            public string Name;
            public string Result = "Passed";
            public string Tc = "";
            public string[] Categories = new string[0];
            public string Message = "";
        }

        private static Spec Case(string name, string result = "Passed", string tc = "", string categories = "", string message = "")
        {
            return new Spec
            {
                Name = name,
                Result = result,
                Tc = tc,
                Categories = categories.Length == 0 ? new string[0] : categories.Split(','),
                Message = message
            };
        }

        /// <summary>어셈블리 하나, 클래스 하나를 가진 NUnit3 형식 결과 XML 을 만든다.</summary>
        private static string Xml(string fixtureCategory, params Spec[] cases)
        {
            var sb = new StringBuilder();
            sb.Append("<test-run id=\"2\" start-time=\"2026-11-01 15:07:41Z\" duration=\"0.284\">");
            sb.Append("<test-suite type=\"TestSuite\" name=\"Root\">");
            sb.Append("<test-suite type=\"Assembly\" name=\"Game.Tests.dll\">");
            sb.Append("<test-suite type=\"TestFixture\" name=\"RoundTests\">");
            if (fixtureCategory.Length > 0)
                sb.Append("<properties><property name=\"Category\" value=\"" + fixtureCategory + "\" /></properties>");
            foreach (var c in cases)
            {
                sb.Append("<test-case name=\"" + c.Name + "\" fullname=\"Game.RoundTests." + c.Name + "\" result=\"" + c.Result + "\" duration=\"0.001\">");
                sb.Append("<properties>");
                foreach (var cat in c.Categories) sb.Append("<property name=\"Category\" value=\"" + cat + "\" />");
                if (c.Tc.Length > 0) sb.Append("<property name=\"TC\" value=\"" + c.Tc + "\" />");
                sb.Append("<property name=\"retryIteration\" value=\"0\" />");
                sb.Append("</properties>");
                if (c.Result == "Failed")
                    sb.Append("<failure><message><![CDATA[" + c.Message + "]]></message><stack-trace><![CDATA[at Game.RoundTests." + c.Name + " () in RoundTests.cs:10]]></stack-trace></failure>");
                if (c.Result == "Skipped")
                    sb.Append("<reason><message><![CDATA[" + c.Message + "]]></message></reason>");
                sb.Append("</test-case>");
            }
            sb.Append("</test-suite></test-suite></test-suite></test-run>");
            return sb.ToString();
        }

        private static RunReport Build(string xml, string known = null, string spec = null, string idPattern = null)
        {
            return ReportBuilder.Build(
                NUnitXmlParser.Parse(xml),
                known == null ? null : KnownDefectList.Parse(known),
                spec == null ? null : RequirementCatalog.FromText(spec, idPattern),
                "제목");
        }

        // ───────────── 결과 XML 읽기 ─────────────

        [Test]
        public void 빈_문자열은_ReportException_이다()
        {
            Assert.Throws<ReportException>(() => NUnitXmlParser.Parse("  "));
        }

        [Test]
        public void XML_이_아니면_ReportException_이다()
        {
            Assert.Throws<ReportException>(() => NUnitXmlParser.Parse("이건 XML 이 아니다"));
        }

        [Test]
        public void test_run_이_없으면_ReportException_이다()
        {
            Assert.Throws<ReportException>(() => NUnitXmlParser.Parse("<other />"));
        }

        [Test]
        public void 결과별_개수를_센다()
        {
            var run = NUnitXmlParser.Parse(Xml("",
                Case("a"), Case("b"), Case("c", "Failed", message: "x"), Case("d", "Skipped", message: "나중에"), Case("e", "Inconclusive")));

            Assert.That(run.Cases.Count, Is.EqualTo(5));
            Assert.That(run.Count(TestOutcome.Passed), Is.EqualTo(2));
            Assert.That(run.Count(TestOutcome.Failed), Is.EqualTo(1));
            Assert.That(run.Count(TestOutcome.Skipped), Is.EqualTo(1));
            Assert.That(run.Count(TestOutcome.Inconclusive), Is.EqualTo(1));
            Assert.That(run.StartTime, Is.EqualTo("2026-11-01 15:07:41Z"));
        }

        [Test]
        public void 시험의_Category_와_TC_를_읽는다()
        {
            var run = NUnitXmlParser.Parse(Xml("", Case("a", tc: "ROUND-001", categories: "FR_ROUND_001,Slow")));
            var c = run.Cases.Single();

            Assert.That(c.Tc, Is.EqualTo("ROUND-001"));
            Assert.That(c.Categories, Is.EqualTo(new[] { "FR_ROUND_001", "Slow" }));
            Assert.That(c.Assembly, Is.EqualTo("Game.Tests.dll"));
            Assert.That(c.FullName, Is.EqualTo("Game.RoundTests.a"));
        }

        [Test]
        public void 클래스에_붙은_Category_도_시험이_이어받는다()
        {
            var run = NUnitXmlParser.Parse(Xml("FR_ROUND_003", Case("a", categories: "FR_ROUND_001")));

            Assert.That(run.Cases.Single().Categories, Is.EquivalentTo(new[] { "FR_ROUND_003", "FR_ROUND_001" }));
        }

        [Test]
        public void 같은_Category_가_겹쳐도_한_번만_담는다()
        {
            var run = NUnitXmlParser.Parse(Xml("FR_ROUND_003", Case("a", categories: "FR_ROUND_003")));

            Assert.That(run.Cases.Single().Categories, Is.EqualTo(new[] { "FR_ROUND_003" }));
        }

        [Test]
        public void 실패_메시지와_호출_스택을_읽는다()
        {
            var run = NUnitXmlParser.Parse(Xml("", Case("a", "Failed", message: "  Expected: 30\n  But was:  25\n")));
            var c = run.Cases.Single();

            Assert.That(c.Outcome, Is.EqualTo(TestOutcome.Failed));
            Assert.That(c.Message, Does.Contain("Expected: 30"));
            Assert.That(c.Message, Does.Contain("But was:  25"));
            Assert.That(c.StackTrace, Does.Contain("RoundTests.cs:10"));
        }

        [Test]
        public void 건너뜀_사유도_메시지로_읽는다()
        {
            var run = NUnitXmlParser.Parse(Xml("", Case("a", "Skipped", message: "플랫폼 미지원")));

            Assert.That(run.Cases.Single().Message, Is.EqualTo("플랫폼 미지원"));
        }

        // ───────────── 알려진 결함 목록 ─────────────

        [Test]
        public void 알려진_결함_목록은_주석과_빈_줄을_건너뛰고_세_칸을_읽는다()
        {
            var list = KnownDefectList.Parse("# 설명\n\nROUND-008 | 종료 뒤 제출 | HK-12\r\nROUND-014 | 경계값\nROUND-020\n");

            Assert.That(list.Items.Select(i => i.Key), Is.EqualTo(new[] { "ROUND-008", "ROUND-014", "ROUND-020" }));
            Assert.That(list.Items[0].Reason, Is.EqualTo("종료 뒤 제출"));
            Assert.That(list.Items[0].Ticket, Is.EqualTo("HK-12"));
            Assert.That(list.Items[1].Ticket, Is.EqualTo(""));
            Assert.That(list.Items[2].Reason, Is.EqualTo(""));
        }

        [Test]
        public void TC_가_빈_줄은_ReportException_이다()
        {
            Assert.Throws<ReportException>(() => KnownDefectList.Parse(" | 사유만 있음"));
        }

        [Test]
        public void TC_는_대소문자를_가리지_않고_전체_이름으로도_맞춘다()
        {
            var list = KnownDefectList.Parse("round-008 | 사유\nGame.RoundTests.other | 사유2");
            var byTc = NUnitXmlParser.Parse(Xml("", Case("a", "Failed", tc: "ROUND-008"))).Cases.Single();
            var byName = NUnitXmlParser.Parse(Xml("", Case("other", "Failed"))).Cases.Single();
            var none = NUnitXmlParser.Parse(Xml("", Case("x", "Failed", tc: "ROUND-999"))).Cases.Single();

            Assert.That(list.Find(byTc).Reason, Is.EqualTo("사유"));
            Assert.That(list.Find(byName).Reason, Is.EqualTo("사유2"));
            Assert.That(list.Find(none), Is.Null);
        }

        // ───────────── 요약 ─────────────

        [Test]
        public void 통과율은_건너뛴_시험을_뺀_실행_시험_기준이다()
        {
            var r = Build(Xml("", Case("a"), Case("b"), Case("c"), Case("d", "Failed", message: "x"), Case("e", "Skipped")));

            Assert.That(r.Total, Is.EqualTo(5));
            Assert.That(r.PassRate, Is.EqualTo(0.75).Within(1e-9));
        }

        [Test]
        public void 실행된_시험이_없으면_NoTests_이고_통과율은_0이다()
        {
            var empty = Build(Xml(""));
            var onlySkipped = Build(Xml("", Case("a", "Skipped")));

            Assert.That(empty.Verdict, Is.EqualTo(Verdict.NoTests));
            Assert.That(empty.PassRate, Is.EqualTo(0));
            Assert.That(onlySkipped.Verdict, Is.EqualTo(Verdict.NoTests));
        }

        [Test]
        public void 실패가_없으면_Passed_이다()
        {
            Assert.That(Build(Xml("", Case("a"), Case("b"))).Verdict, Is.EqualTo(Verdict.Passed));
        }

        [Test]
        public void 실패가_전부_알려진_결함이면_PassedWithKnownDefects_이다()
        {
            var r = Build(Xml("", Case("a"), Case("b", "Failed", "ROUND-008", message: "x")), known: "ROUND-008 | 사유");

            Assert.That(r.Verdict, Is.EqualTo(Verdict.PassedWithKnownDefects));
            Assert.That(r.KnownFailures.Count, Is.EqualTo(1));
            Assert.That(r.NewFailures, Is.Empty);
            Assert.That(r.KnownFailures[0].Known.Reason, Is.EqualTo("사유"));
        }

        [Test]
        public void 알려지지_않은_실패가_하나라도_있으면_Failed_이다()
        {
            var r = Build(
                Xml("", Case("a", "Failed", "ROUND-008", message: "x"), Case("b", "Failed", "ROUND-099", message: "y")),
                known: "ROUND-008 | 사유");

            Assert.That(r.Verdict, Is.EqualTo(Verdict.Failed));
            Assert.That(r.KnownFailures.Count, Is.EqualTo(1));
            Assert.That(r.NewFailures.Select(f => f.Case.Tc), Is.EqualTo(new[] { "ROUND-099" }));
        }

        [Test]
        public void TC_가_없는_실패는_알려진_결함으로_취급하지_않는다()
        {
            var r = Build(Xml("", Case("a", "Failed", message: "x")), known: "ROUND-008 | 사유");

            Assert.That(r.NewFailures.Count, Is.EqualTo(1));
        }

        [Test]
        public void 목록에_있지만_모두_통과한_결함은_고쳐진_후보이다()
        {
            var r = Build(Xml("", Case("a", tc: "ROUND-008")), known: "ROUND-008 | 사유");

            Assert.That(r.FixedKnownDefects.Select(d => d.Key), Is.EqualTo(new[] { "ROUND-008" }));
            Assert.That(r.UnseenKnownDefects, Is.Empty);
        }

        [Test]
        public void 목록에_있지만_결과에_없는_결함은_Unseen_이다()
        {
            var r = Build(Xml("", Case("a")), known: "ROUND-777 | 사유");

            Assert.That(r.UnseenKnownDefects.Select(d => d.Key), Is.EqualTo(new[] { "ROUND-777" }));
            Assert.That(r.FixedKnownDefects, Is.Empty);
        }

        // ───────────── 요구사항 ─────────────

        [Test]
        public void Category_를_요구사항_ID_로_되돌린다()
        {
            Assert.That(RequirementId.FromCategory("FR_ORDER_006"), Is.EqualTo("FR-ORDER-006"));
            Assert.That(RequirementId.FromCategory("NFR_PERF_01"), Is.EqualTo("NFR-PERF-01"));
            Assert.That(RequirementId.FromCategory("Slow"), Is.Null);
            Assert.That(RequirementId.FromCategory("Smoke_Test"), Is.Null);
            Assert.That(RequirementId.FromCategory(""), Is.Null);
        }

        [Test]
        public void 요구사항별로_시험_통과_실패를_센다()
        {
            var r = Build(Xml("",
                Case("a", categories: "FR_ORDER_006,Slow"),
                Case("b", "Failed", categories: "FR_ORDER_006", message: "x"),
                Case("c", categories: "FR_ORDER_006,FR_ROUND_003"),
                Case("d", "Skipped", categories: "FR_ROUND_003")));

            Assert.That(r.Requirements.Select(x => x.Id), Is.EqualTo(new[] { "FR-ORDER-006", "FR-ROUND-003" }));
            var order = r.Requirements.Single(x => x.Id == "FR-ORDER-006");
            Assert.That(new[] { order.Cases, order.Passed, order.Failed, order.Skipped }, Is.EqualTo(new[] { 3, 2, 1, 0 }));
            var round = r.Requirements.Single(x => x.Id == "FR-ROUND-003");
            Assert.That(new[] { round.Cases, round.Passed, round.Failed, round.Skipped }, Is.EqualTo(new[] { 2, 1, 0, 1 }));
        }

        [Test]
        public void 한_시험이_요구사항_여럿을_검증하면_각각에_센다()
        {
            var r = Build(Xml("", Case("a", categories: "FR_A_001,FR_B_002")));

            Assert.That(r.Requirements.Select(x => x.Cases), Is.EqualTo(new[] { 1, 1 }));
        }

        [Test]
        public void 요구사항_목록이_있으면_시험이_없는_요구사항과_영역별_개수를_센다()
        {
            var spec = "FR-ORDER-006 은 주문 생성. FR-ORDER-007 은 취소. FR-MOVE-001 은 이동. FR-MOVE-002 도 이동. FR-ORDER-006 (다시 언급)";
            var r = Build(Xml("", Case("a", categories: "FR_ORDER_006")), spec: spec);

            Assert.That(r.HasRequirementCatalog, Is.True);
            Assert.That(r.CatalogTotal, Is.EqualTo(4));
            Assert.That(r.CatalogCovered, Is.EqualTo(1));
            Assert.That(r.UncoveredRequirements, Is.EqualTo(new[] { "FR-ORDER-007", "FR-MOVE-001", "FR-MOVE-002" }));
            var order = r.Areas.Single(a => a.Area == "FR-ORDER");
            Assert.That(new[] { order.Total, order.Covered }, Is.EqualTo(new[] { 2, 1 }));
            var move = r.Areas.Single(a => a.Area == "FR-MOVE");
            Assert.That(new[] { move.Total, move.Covered }, Is.EqualTo(new[] { 2, 0 }));
        }

        [Test]
        public void ID_패턴을_주면_문서_번호처럼_ID_가_아닌_것을_뺀다()
        {
            var spec = "문서번호 HK-FS-001. 요구사항 FR-ORDER-006.";

            Assert.That(RequirementCatalog.FromText(spec).Ids, Is.EqualTo(new[] { "HK-FS-001", "FR-ORDER-006" }));
            Assert.That(RequirementCatalog.FromText(spec, @"\bFR-[A-Z]+-\d{3}\b").Ids, Is.EqualTo(new[] { "FR-ORDER-006" }));
        }

        [Test]
        public void 요구사항_목록이_없으면_미연결_계산을_하지_않는다()
        {
            var r = Build(Xml("", Case("a", categories: "FR_ORDER_006")));

            Assert.That(r.HasRequirementCatalog, Is.False);
            Assert.That(r.UncoveredRequirements, Is.Empty);
            Assert.That(r.Areas, Is.Empty);
        }

        [Test]
        public void 어셈블리별로_센다()
        {
            var r = Build(Xml("", Case("a"), Case("b", "Failed", message: "x")));

            Assert.That(r.Assemblies.Count, Is.EqualTo(1));
            Assert.That(new[] { r.Assemblies[0].Cases, r.Assemblies[0].Passed, r.Assemblies[0].Failed }, Is.EqualTo(new[] { 2, 1, 1 }));
        }

        // ───────────── 마크다운 ─────────────

        [Test]
        public void 마크다운에_판정_개수_실패_표가_들어간다()
        {
            var r = Build(
                Xml("", Case("a"), Case("b", "Failed", "ROUND-008", "FR_ROUND_003", "Expected: 30\n  But was:  25")),
                known: "ROUND-008 | 종료 뒤 제출");
            var md = MarkdownRenderer.Render(r);

            Assert.That(md, Does.StartWith("# 제목"));
            Assert.That(md, Does.Contain("**판정: 알려진 결함만 실패**"));
            Assert.That(md, Does.Contain("| 2 | 1 | 1 | 0 | 0 | 50.0% |"));
            Assert.That(md, Does.Contain("알려진 결함으로 표시된 실패 (1건)"));
            Assert.That(md, Does.Contain("| ROUND-008 | FR-ROUND-003 | b | Expected: 30 But was: 25 | 종료 뒤 제출 |"));
        }

        [Test]
        public void 표를_깨는_문자는_이스케이프하고_긴_메시지는_줄인다()
        {
            var longMessage = "a|b " + new string('가', 400);
            var md = MarkdownRenderer.Render(Build(Xml("", Case("t", "Failed", message: longMessage))));

            Assert.That(md, Does.Contain("a\\|b"));
            Assert.That(md, Does.Contain("…"));
            Assert.That(md, Does.Not.Contain(new string('가', 200)));
            Assert.That(md, Does.Contain("새 실패 (1건)"));
        }

        [Test]
        public void 요구사항_목록이_있을_때만_커버리지_절이_나온다()
        {
            var without = MarkdownRenderer.Render(Build(Xml("", Case("a", categories: "FR_ORDER_006"))));
            var with = MarkdownRenderer.Render(Build(Xml("", Case("a", categories: "FR_ORDER_006")), spec: "FR-ORDER-006 FR-MOVE-001"));

            Assert.That(without, Does.Not.Contain("요구사항 커버리지"));
            Assert.That(with, Does.Contain("요구사항 커버리지"));
            Assert.That(with, Does.Contain("2건 중 시험이 연결된 것은 1건(50.0%)"));
            Assert.That(with, Does.Contain("FR-MOVE-001"));
        }

        [Test]
        public void 판정_글자가_모든_판정에_있다()
        {
            foreach (Verdict v in System.Enum.GetValues(typeof(Verdict)))
                Assert.That(MarkdownRenderer.VerdictText(v), Is.Not.Empty);
        }
    }
}
