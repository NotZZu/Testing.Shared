using System;
using System.Collections.Generic;
using System.Linq;

namespace Testing.Shared.Generator
{
    /// <summary>실행으로 검증된 case 하나(예시 후보).</summary>
    public sealed class ExampleCase
    {
        public string RequirementId;
        public string Module;
        public string Title;
        public List<string> Classes = new List<string>();   // case 가 만든 객체의 클래스
        public string Text;                                  // 프롬프트에 넣을 case JSON(한 줄)
    }

    /// <summary>
    /// 검증된 case 모음에서 이번 요구사항과 시험 대상 클래스가 가장 많이 겹치는 예시를 고른다.
    /// 같은 요구사항의 case 는 고르지 않고, 한 요구사항에서 하나만 고른다.
    /// </summary>
    public sealed class ExamplePool
    {
        public readonly List<ExampleCase> Items = new List<ExampleCase>();

        public static ExamplePool FromJson(object parsed)
        {
            var pool = new ExamplePool();
            if (!(parsed is List<object> list)) return pool;
            foreach (var o in list.OfType<Dictionary<string, object>>())
            {
                var e = new ExampleCase
                {
                    RequirementId = o.TryGetValue("requirementId", out var r) ? r as string : null,
                    Module = o.TryGetValue("module", out var m) ? m as string : null,
                    Title = o.TryGetValue("title", out var t) ? t as string : null,
                    Text = o.TryGetValue("text", out var x) ? x as string : null,
                };
                if (o.TryGetValue("classes", out var c) && c is List<object> cl) e.Classes.AddRange(cl.OfType<string>());
                if (!string.IsNullOrEmpty(e.RequirementId) && !string.IsNullOrEmpty(e.Text)) pool.Items.Add(e);
            }
            return pool;
        }

        public IReadOnlyList<ExampleCase> Select(string requirementId, string module, IEnumerable<string> targetClasses, int max = 2)
        {
            var targets = new HashSet<string>(targetClasses ?? Enumerable.Empty<string>());
            if (targets.Count == 0) return new List<ExampleCase>();
            var ranked = Items
                .Where(e => e.RequirementId != requirementId)
                .Select(e => new { e, overlap = e.Classes.Count(targets.Contains), same = e.Module == module ? 1 : 0 })
                .Where(x => x.overlap > 0)
                .OrderByDescending(x => x.overlap).ThenByDescending(x => x.same).ThenBy(x => x.e.Text.Length).ThenBy(x => x.e.RequirementId, StringComparer.Ordinal)
                .ToList();
            var picked = new List<ExampleCase>();
            foreach (var x in ranked)
            {
                if (picked.Any(p => p.RequirementId == x.e.RequirementId)) continue;
                picked.Add(x.e);
                if (picked.Count >= max) break;
            }
            return picked;
        }

        public static string Format(IEnumerable<ExampleCase> picked) =>
            string.Join("\n", picked.Select(e => "- " + e.RequirementId + (string.IsNullOrEmpty(e.Title) ? "" : " \"" + e.Title + "\"") + ": " + e.Text));
    }
}
