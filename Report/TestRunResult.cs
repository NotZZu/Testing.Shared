using System.Collections.Generic;
using System.Linq;

namespace Testing.Shared.Report
{
    public enum TestOutcome
    {
        Passed,
        Failed,
        Skipped,
        Inconclusive
    }

    /// <summary>NUnit 결과 XML 의 test-case 하나.</summary>
    public sealed class CaseResult
    {
        public string FullName { get; set; }
        public string Name { get; set; }
        /// <summary>어셈블리 이름(예: HellsKitchen.Tests.EditMode.dll). 없으면 빈 문자열.</summary>
        public string Assembly { get; set; }
        public TestOutcome Outcome { get; set; }
        public double DurationSeconds { get; set; }
        /// <summary>실패/건너뜀 사유. 없으면 빈 문자열.</summary>
        public string Message { get; set; }
        public string StackTrace { get; set; }
        /// <summary>[Tc("...")] 로 붙인 TC ID(프로퍼티 TC). 없으면 빈 문자열.</summary>
        public string Tc { get; set; }
        /// <summary>시험, 클래스, 어셈블리에 붙은 NUnit Category 이름 전부(중복 제거).</summary>
        public List<string> Categories { get; } = new List<string>();
    }

    /// <summary>결과 XML 한 개를 읽은 결과.</summary>
    public sealed class TestRunResult
    {
        public string StartTime { get; set; }
        public double DurationSeconds { get; set; }
        public List<CaseResult> Cases { get; } = new List<CaseResult>();

        public int Count(TestOutcome outcome)
        {
            return Cases.Count(c => c.Outcome == outcome);
        }
    }
}
