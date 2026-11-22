using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Testing.Shared.Triage
{
    /// <summary>검토 보고서의 항목 하나: 실패 입력, 중복 조회 결과, 분류 결과(분류 불가이면 null 과 사유).</summary>
    public sealed class ReviewItem
    {
        public FailureInput Failure;
        public LookupResult Lookup = new LookupResult();
        public TriageResult Result;
        /// <summary>분류하지 못한 사유. Result 가 null 일 때 채운다.</summary>
        public string UnclassifiedReason = "";
    }

    /// <summary>분류 결과와 중복 후보를 사람이 검토할 Markdown 표로 만든다. Jira 에는 아무것도 쓰지 않는다.</summary>
    public static class ReviewReport
    {
        public static string Render(IList<ReviewItem> items, FailureExtraction extraction, string title = "실패 분류 검토 보고서")
        {
            var sb = new StringBuilder();
            sb.Append("# ").Append(title).Append("\n\n");

            var classified = items.Where(i => i.Result != null).ToList();
            var unclassified = items.Where(i => i.Result == null).ToList();
            var review = classified.Where(i => i.Result.NeedsHumanReview).ToList();

            sb.Append("## 요약\n\n| 항목 | 건수 |\n|---|---|\n");
            if (extraction != null)
            {
                sb.Append("| 전체 시험 | ").Append(extraction.Total).Append(" |\n");
                sb.Append("| 통과 | ").Append(extraction.Passed).Append(" |\n");
                sb.Append("| 건너뜀 | ").Append(extraction.Skipped).Append(" |\n");
                sb.Append("| 알려진 결함(분류 제외) | ").Append(extraction.KnownDefects.Count).Append(" |\n");
            }

            sb.Append("| 분류 대상 실패 | ").Append(items.Count).Append(" |\n");
            sb.Append("| 분류 완료 | ").Append(classified.Count).Append(" |\n");
            sb.Append("| 분류 불가 | ").Append(unclassified.Count).Append(" |\n");
            sb.Append("| 사람 확인 우선 | ").Append(review.Count).Append(" |\n\n");

            sb.Append("## 분류 결과\n\n");
            if (classified.Count == 0) sb.Append("분류 완료 건 없음\n\n");
            else
            {
                sb.Append("| 시험 | 요구사항 | 분류 | 확신 | 조치 | 중복 후보 | 확인 |\n|---|---|---|---|---|---|---|\n");
                foreach (var i in classified)
                {
                    var r = i.Result;
                    sb.Append("| ").Append(Cell(i.Failure.FullName))
                      .Append(" | ").Append(Cell(Join(r.RequirementIds)))
                      .Append(" | ").Append(r.Category)
                      .Append(" | ").Append(r.Confidence)
                      .Append(" | ").Append(r.Action)
                      .Append(" | ").Append(Cell(Join(i.Lookup.Keys())))
                      .Append(" | ").Append(r.NeedsHumanReview ? "필요" : "-").Append(" |\n");
                }

                sb.Append('\n');
            }

            foreach (var i in classified)
                AppendDetail(sb, i);

            sb.Append("## 분류 불가\n\n");
            if (unclassified.Count == 0) sb.Append("없음\n\n");
            else
            {
                sb.Append("| 시험 | 사유 |\n|---|---|\n");
                foreach (var i in unclassified)
                    sb.Append("| ").Append(Cell(i.Failure.FullName)).Append(" | ").Append(Cell(i.UnclassifiedReason.Length > 0 ? i.UnclassifiedReason : "사유 없음")).Append(" |\n");
                sb.Append('\n');
            }

            if (extraction != null && extraction.KnownDefects.Count > 0)
            {
                sb.Append("## 알려진 결함(분류 제외)\n\n| 시험 | TC |\n|---|---|\n");
                foreach (var k in extraction.KnownDefects)
                    sb.Append("| ").Append(Cell(k.FullName)).Append(" | ").Append(Cell(k.Tc)).Append(" |\n");
                sb.Append('\n');
            }

            return sb.ToString();
        }

        private static void AppendDetail(StringBuilder sb, ReviewItem i)
        {
            var r = i.Result;
            sb.Append("### ").Append(i.Failure.FullName).Append("\n\n");
            sb.Append("| 항목 | 내용 |\n|---|---|\n");
            sb.Append("| 요약 | ").Append(Cell(r.Summary)).Append(" |\n");
            sb.Append("| 추정 원인 | ").Append(Cell(r.SuspectedCause)).Append(" |\n");
            sb.Append("| 근거 | ").Append(Cell(r.Evidence.Count == 0 ? "-" : string.Join(" / ", r.Evidence))).Append(" |\n");
            sb.Append("| 조치 제안 | ").Append(r.Action).Append(r.NeedsHumanReview ? " (사람 확인 필요)" : "").Append(" |\n");
            if (r.DuplicateOf.Count > 0) sb.Append("| 중복 판단 | ").Append(Cell(Join(r.DuplicateOf))).Append(" |\n");
            if (r.IssueDraft != null)
            {
                sb.Append("| 이슈 초안 유형 | ").Append(Cell(r.IssueDraft.IssueType)).Append(", 우선순위 ").Append(Cell(r.IssueDraft.Priority)).Append(" |\n");
                sb.Append("| 이슈 초안 라벨 | ").Append(Cell(r.IssueDraft.Labels.Count == 0 ? "-" : Join(r.IssueDraft.Labels))).Append(" |\n");
                sb.Append("| 이슈 초안 설명 | ").Append(Cell(r.IssueDraft.Description)).Append(" |\n");
            }

            if (i.Failure.Truncated) sb.Append("| 비고 | 입력이 길어 일부를 잘라 분류함 |\n");
            sb.Append('\n');

            if (i.Lookup.Candidates.Count > 0)
            {
                sb.Append("중복 후보\n\n| 키 | 요약 | 상태 | 수정일 | 조회 단계 |\n|---|---|---|---|---|\n");
                foreach (var c in i.Lookup.Candidates)
                    sb.Append("| ").Append(Cell(c.Key)).Append(" | ").Append(Cell(c.Summary)).Append(" | ").Append(Cell(c.Status))
                      .Append(" | ").Append(Cell(c.Updated)).Append(" | ").Append(c.Stage).Append("차 |\n");
                sb.Append('\n');
            }

            if (i.Lookup.Error.Length > 0)
                sb.Append("중복 조회 오류: ").Append(i.Lookup.Error).Append("\n\n");
            if (i.Lookup.ExecutedQueries.Count > 0)
                sb.Append("실행한 조회: ").Append(string.Join(" ; ", i.Lookup.ExecutedQueries.Select(q => "`" + q.Replace("`", "'") + "`"))).Append("\n\n");
        }

        private static string Join(IEnumerable<string> values) => string.Join(", ", values);

        /// <summary>표 칸에 넣을 수 있게 줄바꿈과 세로선을 정리한다.</summary>
        private static string Cell(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Replace("\r", "").Replace("\n", " ").Replace("|", "\\|");
        }
    }
}
