using System;
using System.Collections.Generic;
using System.Linq;

namespace Testing.Shared.Report
{
    public enum Verdict
    {
        /// <summary>실패 없음.</summary>
        Passed,
        /// <summary>실패는 있으나 전부 알려진 결함.</summary>
        PassedWithKnownDefects,
        /// <summary>알려지지 않은 실패가 있다.</summary>
        Failed,
        /// <summary>실행된 시험이 없다(통과·실패 0건).</summary>
        NoTests
    }

    public sealed class FailureEntry
    {
        public CaseResult Case { get; set; }
        /// <summary>알려진 결함이면 그 항목, 아니면 null.</summary>
        public KnownDefect Known { get; set; }
        /// <summary>이 시험이 붙은 요구사항 ID(원래 형태).</summary>
        public List<string> Requirements { get; } = new List<string>();
    }

    public sealed class RequirementRow
    {
        public string Id { get; set; }
        public int Cases { get; set; }
        public int Passed { get; set; }
        public int Failed { get; set; }
        public int Skipped { get; set; }
    }

    /// <summary>요구사항 영역(FR-ORDER 등)별 전체/연결 개수. 요구사항 목록을 받았을 때만 만든다.</summary>
    public sealed class AreaRow
    {
        public string Area { get; set; }
        public int Total { get; set; }
        public int Covered { get; set; }
    }

    public sealed class AssemblyRow
    {
        public string Name { get; set; }
        public int Cases { get; set; }
        public int Passed { get; set; }
        public int Failed { get; set; }
        public int Skipped { get; set; }
    }

    /// <summary>요구사항 목록(명세서에서 뽑은 전체 ID). 시험이 하나도 없는 요구사항을 찾는 데 쓴다.</summary>
    public sealed class RequirementCatalog
    {
        public List<string> Ids { get; } = new List<string>();

        public static RequirementCatalog FromText(string text, string idPattern = null)
        {
            var catalog = new RequirementCatalog();
            catalog.Ids.AddRange(RequirementId.FindAll(text, idPattern));
            return catalog;
        }
    }

    /// <summary>한 번의 시험 실행을 요약한 결과. 렌더러가 이것을 문서로 바꾼다.</summary>
    public sealed class RunReport
    {
        public string Title { get; set; }
        public string StartTime { get; set; }
        public double DurationSeconds { get; set; }

        public int Total { get; set; }
        public int Passed { get; set; }
        public int Failed { get; set; }
        public int Skipped { get; set; }
        public int Inconclusive { get; set; }

        /// <summary>통과 / (통과 + 실패 + 보류). 건너뛴 시험은 뺀다. 실행된 시험이 없으면 0.</summary>
        public double PassRate { get; set; }
        public Verdict Verdict { get; set; }

        public List<FailureEntry> KnownFailures { get; } = new List<FailureEntry>();
        public List<FailureEntry> NewFailures { get; } = new List<FailureEntry>();
        /// <summary>목록에 있는데 지금은 모두 통과한 항목. 고쳐졌다면 목록에서 뺄 후보.</summary>
        public List<KnownDefect> FixedKnownDefects { get; } = new List<KnownDefect>();
        /// <summary>목록에 있는데 이번 결과에 해당 시험이 없는 항목. 시험이 지워졌거나 TC 가 바뀐 것일 수 있다.</summary>
        public List<KnownDefect> UnseenKnownDefects { get; } = new List<KnownDefect>();
        public List<RequirementRow> Requirements { get; } = new List<RequirementRow>();
        /// <summary>요구사항 목록을 받았을 때만 채운다. 시험이 하나도 연결되지 않은 요구사항.</summary>
        public List<string> UncoveredRequirements { get; } = new List<string>();
        public bool HasRequirementCatalog { get; set; }
        /// <summary>요구사항 목록의 전체 개수와, 그중 시험이 하나 이상 연결된 개수.</summary>
        public int CatalogTotal { get; set; }
        public int CatalogCovered { get; set; }
        public List<AreaRow> Areas { get; } = new List<AreaRow>();
        public List<AssemblyRow> Assemblies { get; } = new List<AssemblyRow>();
    }

    public static class ReportBuilder
    {
        public static RunReport Build(TestRunResult run, KnownDefectList known, RequirementCatalog catalog, string title)
        {
            if (run == null) throw new ArgumentNullException("run");
            known = known ?? new KnownDefectList();

            var report = new RunReport
            {
                Title = title ?? "",
                StartTime = run.StartTime,
                DurationSeconds = run.DurationSeconds,
                Total = run.Cases.Count,
                Passed = run.Count(TestOutcome.Passed),
                Failed = run.Count(TestOutcome.Failed),
                Skipped = run.Count(TestOutcome.Skipped),
                Inconclusive = run.Count(TestOutcome.Inconclusive)
            };

            var executed = report.Passed + report.Failed + report.Inconclusive;
            report.PassRate = executed == 0 ? 0 : (double)report.Passed / executed;

            foreach (var c in run.Cases.Where(x => x.Outcome == TestOutcome.Failed))
            {
                var entry = new FailureEntry { Case = c, Known = known.Find(c) };
                entry.Requirements.AddRange(RequirementsOf(c));
                if (entry.Known != null) report.KnownFailures.Add(entry);
                else report.NewFailures.Add(entry);
            }

            foreach (var item in known.Items)
            {
                var matching = run.Cases.Where(c => ReferenceEquals(known.Find(c), item)).ToList();
                if (matching.Count == 0) report.UnseenKnownDefects.Add(item);
                else if (matching.All(c => c.Outcome == TestOutcome.Passed)) report.FixedKnownDefects.Add(item);
            }

            if (executed == 0) report.Verdict = Verdict.NoTests;
            else if (report.NewFailures.Count > 0) report.Verdict = Verdict.Failed;
            else if (report.KnownFailures.Count > 0) report.Verdict = Verdict.PassedWithKnownDefects;
            else report.Verdict = Verdict.Passed;

            BuildRequirementRows(run, report);
            if (catalog != null)
            {
                report.HasRequirementCatalog = true;
                var covered = new HashSet<string>(report.Requirements.Select(r => r.Id));
                report.UncoveredRequirements.AddRange(catalog.Ids.Where(id => !covered.Contains(id)));
                report.CatalogTotal = catalog.Ids.Count;
                report.CatalogCovered = catalog.Ids.Count - report.UncoveredRequirements.Count;
                foreach (var group in catalog.Ids.GroupBy(RequirementId.AreaOf))
                {
                    report.Areas.Add(new AreaRow
                    {
                        Area = group.Key,
                        Total = group.Count(),
                        Covered = group.Count(id => covered.Contains(id))
                    });
                }
            }

            foreach (var group in run.Cases.GroupBy(c => c.Assembly).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                report.Assemblies.Add(new AssemblyRow
                {
                    Name = group.Key.Length == 0 ? "(알 수 없음)" : group.Key,
                    Cases = group.Count(),
                    Passed = group.Count(c => c.Outcome == TestOutcome.Passed),
                    Failed = group.Count(c => c.Outcome == TestOutcome.Failed),
                    Skipped = group.Count(c => c.Outcome == TestOutcome.Skipped)
                });
            }

            return report;
        }

        private static IEnumerable<string> RequirementsOf(CaseResult c)
        {
            return c.Categories.Select(RequirementId.FromCategory).Where(id => id != null).Distinct();
        }

        private static void BuildRequirementRows(TestRunResult run, RunReport report)
        {
            var rows = new Dictionary<string, RequirementRow>();
            foreach (var c in run.Cases)
            {
                foreach (var id in RequirementsOf(c))
                {
                    RequirementRow row;
                    if (!rows.TryGetValue(id, out row))
                    {
                        row = new RequirementRow { Id = id };
                        rows[id] = row;
                    }
                    row.Cases++;
                    if (c.Outcome == TestOutcome.Passed) row.Passed++;
                    else if (c.Outcome == TestOutcome.Failed) row.Failed++;
                    else if (c.Outcome == TestOutcome.Skipped) row.Skipped++;
                }
            }
            report.Requirements.AddRange(rows.Values.OrderBy(r => r.Id, StringComparer.Ordinal));
        }
    }
}
