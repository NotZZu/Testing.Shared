using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Testing.Shared.Report
{
    /// <summary>요약을 마크다운으로 만든다. GitHub Actions 의 작업 요약(GITHUB_STEP_SUMMARY)에 그대로 붙일 수 있다.</summary>
    public static class MarkdownRenderer
    {
        private const int MaxMessageLength = 160;

        public static string VerdictText(Verdict verdict)
        {
            switch (verdict)
            {
                case Verdict.Passed: return "통과";
                case Verdict.PassedWithKnownDefects: return "알려진 결함만 실패";
                case Verdict.Failed: return "실패(새 실패 있음)";
                default: return "실행된 시험 없음";
            }
        }

        public static string Render(RunReport r)
        {
            var sb = new StringBuilder();
            sb.Append("# ").Append(string.IsNullOrEmpty(r.Title) ? "시험 결과" : r.Title).Append('\n').Append('\n');

            sb.Append("**판정: ").Append(VerdictText(r.Verdict)).Append("**\n\n");
            sb.Append("| 전체 | 통과 | 실패 | 건너뜀 | 보류 | 통과율 | 소요 |\n");
            sb.Append("|---:|---:|---:|---:|---:|---:|---:|\n");
            sb.Append("| ").Append(r.Total).Append(" | ").Append(r.Passed).Append(" | ").Append(r.Failed)
              .Append(" | ").Append(r.Skipped).Append(" | ").Append(r.Inconclusive)
              .Append(" | ").Append(Percent(r.PassRate)).Append(" | ")
              .Append(r.DurationSeconds.ToString("0.0", CultureInfo.InvariantCulture)).Append("초 |\n");
            if (!string.IsNullOrEmpty(r.StartTime))
                sb.Append("\n시작: ").Append(r.StartTime).Append('\n');

            RenderFailures(sb, "새 실패", r.NewFailures);
            RenderFailures(sb, "알려진 결함으로 표시된 실패", r.KnownFailures);

            if (r.FixedKnownDefects.Count > 0)
            {
                sb.Append("\n## 고쳐진 것으로 보이는 알려진 결함\n\n");
                sb.Append("목록에는 있지만 이번에는 모두 통과했다. 목록에서 뺄지 검토한다.\n\n");
                foreach (var d in r.FixedKnownDefects) sb.Append("- ").Append(d.Key).Append(Detail(d)).Append('\n');
            }
            if (r.UnseenKnownDefects.Count > 0)
            {
                sb.Append("\n## 이번 결과에 없는 알려진 결함\n\n");
                sb.Append("목록에는 있지만 해당 시험이 결과에 없다. 시험이 지워졌거나 TC 가 바뀌었는지 확인한다.\n\n");
                foreach (var d in r.UnseenKnownDefects) sb.Append("- ").Append(d.Key).Append(Detail(d)).Append('\n');
            }

            if (r.Requirements.Count > 0)
            {
                sb.Append("\n## 요구사항별 시험 현황\n\n");
                sb.Append("| 요구사항 | 시험 | 통과 | 실패 | 건너뜀 |\n|---|---:|---:|---:|---:|\n");
                foreach (var row in r.Requirements)
                    sb.Append("| ").Append(row.Id).Append(" | ").Append(row.Cases).Append(" | ").Append(row.Passed)
                      .Append(" | ").Append(row.Failed).Append(" | ").Append(row.Skipped).Append(" |\n");
            }
            if (r.HasRequirementCatalog)
            {
                sb.Append("\n## 요구사항 커버리지\n\n");
                var covered = r.CatalogTotal == 0 ? 0 : (double)r.CatalogCovered / r.CatalogTotal;
                sb.Append("명세서 요구사항 ").Append(r.CatalogTotal).Append("건 중 시험이 연결된 것은 ")
                  .Append(r.CatalogCovered).Append("건(").Append(Percent(covered)).Append(")이다.\n\n");
                sb.Append("| 영역 | 전체 | 연결 | 미연결 |\n|---|---:|---:|---:|\n");
                foreach (var a in r.Areas)
                    sb.Append("| ").Append(a.Area).Append(" | ").Append(a.Total).Append(" | ").Append(a.Covered)
                      .Append(" | ").Append(a.Total - a.Covered).Append(" |\n");
                if (r.UncoveredRequirements.Count > 0)
                {
                    sb.Append("\n<details><summary>시험이 연결되지 않은 요구사항 ").Append(r.UncoveredRequirements.Count).Append("건</summary>\n\n");
                    sb.Append(string.Join(", ", r.UncoveredRequirements)).Append("\n\n</details>\n");
                }
            }

            if (r.Assemblies.Count > 0)
            {
                sb.Append("\n## 어셈블리별\n\n| 어셈블리 | 시험 | 통과 | 실패 | 건너뜀 |\n|---|---:|---:|---:|---:|\n");
                foreach (var a in r.Assemblies)
                    sb.Append("| ").Append(Escape(a.Name)).Append(" | ").Append(a.Cases).Append(" | ").Append(a.Passed)
                      .Append(" | ").Append(a.Failed).Append(" | ").Append(a.Skipped).Append(" |\n");
            }

            return sb.ToString();
        }

        private static void RenderFailures(StringBuilder sb, string heading, List<FailureEntry> entries)
        {
            if (entries.Count == 0) return;
            sb.Append("\n## ").Append(heading).Append(" (").Append(entries.Count).Append("건)\n\n");
            sb.Append("| TC | 요구사항 | 시험 | 메시지 | 사유 |\n|---|---|---|---|---|\n");
            foreach (var e in entries)
            {
                sb.Append("| ").Append(Escape(e.Case.Tc.Length == 0 ? "-" : e.Case.Tc))
                  .Append(" | ").Append(Escape(e.Requirements.Count == 0 ? "-" : string.Join(", ", e.Requirements)))
                  .Append(" | ").Append(Escape(e.Case.Name))
                  .Append(" | ").Append(Escape(Shorten(e.Case.Message)))
                  .Append(" | ").Append(Escape(e.Known == null ? "-" : (e.Known.Reason.Length == 0 ? "-" : e.Known.Reason) + (e.Known.Ticket.Length == 0 ? "" : " (" + e.Known.Ticket + ")")))
                  .Append(" |\n");
            }
        }

        private static string Detail(KnownDefect d)
        {
            return d.Reason.Length == 0 ? "" : ": " + d.Reason;
        }

        private static string Percent(double rate)
        {
            return (rate * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%";
        }

        private static string Shorten(string message)
        {
            var oneLine = message.Replace("\r", " ").Replace("\n", " ");
            while (oneLine.Contains("  ")) oneLine = oneLine.Replace("  ", " ");
            oneLine = oneLine.Trim();
            return oneLine.Length <= MaxMessageLength ? oneLine : oneLine.Substring(0, MaxMessageLength) + "…";
        }

        private static string Escape(string text)
        {
            return text.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
        }
    }
}
