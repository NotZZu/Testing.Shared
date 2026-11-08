using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Testing.Shared.Generator
{
    /// <summary>모델을 한 번 부를 때 요구사항을 몇 건씩 담을지.</summary>
    public enum CallGranularity
    {
        /// <summary>요구사항 1건당 호출(기본). 환각이 가장 적고 재시도 비용이 작다.</summary>
        Requirement,
        /// <summary>같은 모듈의 요구사항을 한 번에.</summary>
        Module,
        /// <summary>대상 전체를 한 번에.</summary>
        All,
    }

    /// <summary>생성 대상 한 건과 그 처리 방식.</summary>
    public sealed class BatchItem
    {
        public RequirementInput Requirement;
        public string Module;                    // 예: "FRESH". Module 단위 묶음에 쓴다.
        public IList<string> TargetClasses;      // 2단계 카탈로그에 넣을 클래스
        public bool DesignOnly;                  // C 분류: TC 설계만
    }

    public sealed class BatchResult
    {
        public CallGranularity Granularity;
        public List<RequirementResult> Results = new List<RequirementResult>();
        public int Calls;
        public int InputTokens;
        public int OutputTokens;
    }

    /// <summary>여러 요구사항을 granularity 설정에 따라 묶어 처리한다.</summary>
    public static class BatchRunner
    {
        public static BatchResult Run(ILlmClient client, IList<BatchItem> items, ApiCatalog catalog,
            CallGranularity granularity, PipelineOptions options)
        {
            var batch = new BatchResult { Granularity = granularity };
            var counting = new CountingClient(client);

            if (granularity == CallGranularity.Requirement)
            {
                foreach (var item in items)
                    batch.Results.Add(GenerationPipeline.Run(counting, item.Requirement, catalog, item.TargetClasses, item.DesignOnly, options));
            }
            else
            {
                foreach (var group in Group(items, granularity))
                    RunGroup(counting, group, catalog, options, batch.Results);
            }

            batch.Calls = counting.Calls;
            batch.InputTokens = counting.InputTokens;
            batch.OutputTokens = counting.OutputTokens;
            return batch;
        }

        public static List<List<BatchItem>> Group(IList<BatchItem> items, CallGranularity granularity)
        {
            var groups = new List<List<BatchItem>>();
            if (granularity == CallGranularity.All)
            {
                groups.Add(items.ToList());
                return groups;
            }

            var byModule = new Dictionary<string, List<BatchItem>>();
            foreach (var item in items)
            {
                var key = item.Module ?? "";
                if (!byModule.TryGetValue(key, out var list))
                {
                    list = new List<BatchItem>();
                    byModule[key] = list;
                    groups.Add(list);
                }
                list.Add(item);
            }
            return groups;
        }

        // ---------------------------------------------------------------- 묶음 처리

        private static void RunGroup(ILlmClient client, List<BatchItem> group, ApiCatalog catalog, PipelineOptions options, List<RequirementResult> output)
        {
            var results = group.ToDictionary(g => g.Requirement.Id, g => new RequirementResult { RequirementId = g.Requirement.Id });
            var byId = group.ToDictionary(g => g.Requirement.Id);

            // 1단계: 통과한 요구사항은 빼고 남은 것만 다시 받는다.
            var pending = group.Select(g => g.Requirement.Id).ToList();
            string feedback = null;
            for (var attempt = 0; attempt <= options.MaxRetries && pending.Count > 0; attempt++)
            {
                var reqs = pending.Select(id => byId[id].Requirement).ToList();
                var prompt = PromptBuilder.BuildStage1Group(reqs, feedback);
                var response = client.Complete(new LlmRequest { System = prompt.System, User = prompt.User, Stage = "design", RequirementId = GroupKey(reqs), Attempt = attempt });

                var fb = new StringBuilder();
                var parsed = ParseWrapper(response.Text, "designs", out var elements, fb);
                var passed = new HashSet<string>();
                var seen = new HashSet<string>();
                if (parsed)
                {
                    foreach (var el in elements)
                    {
                        var id = IdOf(el);
                        if (id != null) seen.Add(id);
                        if (id == null || !pending.Contains(id) || passed.Contains(id))
                        {
                            fb.Append("- designs: 요청하지 않았거나 중복된 requirementId: ").Append(id ?? "(없음)").Append('\n');
                            continue;
                        }

                        var vr = TcDesignValidator.Validate(el, id, byId[id].Requirement.Stage1Corpus, out var design);
                        var r = results[id];
                        r.Design1.Attempts++;
                        if (vr.IsValid)
                        {
                            r.Design1.Ok = true;
                            r.Design1.Json = Json.ReSerialize(el);
                            r.Design = design;
                            passed.Add(id);
                        }
                        else
                        {
                            AppendPrefixed(fb, id, vr);
                        }
                    }

                    foreach (var id in pending.Where(p => !seen.Contains(p)))
                        fb.Append("- designs: ").Append(id).Append(" 의 객체가 없다\n");
                }

                pending = pending.Where(p => !passed.Contains(p)).ToList();
                feedback = fb.ToString();
                if (pending.Count > 0) foreach (var id in pending) results[id].Design1.Feedbacks.Add(feedback);
            }

            // 2단계
            var stage2 = group.Where(g => results[g.Requirement.Id].Design1.Ok && !g.DesignOnly && g.TargetClasses != null && g.TargetClasses.Count > 0)
                              .Select(g => g.Requirement.Id).ToList();
            var corpus2 = new Dictionary<string, string>();
            var catalogText = new StringBuilder();
            var classes = new List<string>();
            foreach (var id in stage2)
            {
                var sb = new StringBuilder(byId[id].Requirement.RowText);
                foreach (var tc in results[id].Design.TestCases) sb.Append('\n').Append(tc.EvidenceQuote);
                corpus2[id] = sb.ToString();
                foreach (var c in byId[id].TargetClasses) if (!classes.Contains(c)) classes.Add(c);
            }
            if (stage2.Count > 0)
            {
                if (stage2.Any(id => byId[id].TargetClasses.Any(c => c == "PlayerDropThrow" || c == "PlayerInteraction" || c == "PlayerCharacter")) && !classes.Contains("FakeIntentSource"))
                    classes.Add("FakeIntentSource");
                catalogText.Append(catalog.ToPromptText(classes));
            }

            pending = stage2;
            feedback = null;
            for (var attempt = 0; attempt <= options.MaxRetries && pending.Count > 0; attempt++)
            {
                var reqs = pending.Select(id => byId[id].Requirement).ToList();
                var prompt = PromptBuilder.BuildStage2Group(reqs, pending.Select(id => results[id].Design1.Json).ToList(), catalogText.ToString(), feedback);
                var response = client.Complete(new LlmRequest { System = prompt.System, User = prompt.User, Stage = "plan", RequirementId = GroupKey(reqs), Attempt = attempt });

                var fb = new StringBuilder();
                var parsed = ParseWrapper(response.Text, "plans", out var elements, fb);
                var passed = new HashSet<string>();
                var seen = new HashSet<string>();
                if (parsed)
                {
                    foreach (var el in elements)
                    {
                        var id = IdOf(el);
                        if (id != null) seen.Add(id);
                        if (id == null || !pending.Contains(id) || passed.Contains(id))
                        {
                            fb.Append("- plans: 요청하지 않았거나 중복된 requirementId: ").Append(id ?? "(없음)").Append('\n');
                            continue;
                        }

                        var vr = ExecPlanValidator.Validate(el, id, results[id].Design.TestCases.Count, catalog, corpus2[id], out var plan);
                        var r = results[id];
                        r.Plan2.Attempts++;
                        if (vr.IsValid)
                        {
                            r.Plan2.Ok = true;
                            r.Plan2.Json = Json.ReSerialize(el);
                            r.Plan = plan;
                            passed.Add(id);
                        }
                        else
                        {
                            AppendPrefixed(fb, id, vr);
                        }
                    }

                    foreach (var id in pending.Where(p => !seen.Contains(p)))
                        fb.Append("- plans: ").Append(id).Append(" 의 객체가 없다\n");
                }

                pending = pending.Where(p => !passed.Contains(p)).ToList();
                feedback = fb.ToString();
                if (pending.Count > 0) foreach (var id in pending) results[id].Plan2.Feedbacks.Add(feedback);
            }

            foreach (var g in group) output.Add(results[g.Requirement.Id]);
        }

        private static string GroupKey(IList<RequirementInput> reqs) => string.Join("+", reqs.Select(r => r.Id));

        private static string IdOf(object element)
        {
            return element is Dictionary<string, object> o && o.TryGetValue("requirementId", out var v) ? v as string : null;
        }

        private static void AppendPrefixed(StringBuilder sb, string id, ValidationResult vr)
        {
            foreach (var issue in vr.Issues) sb.Append("- [").Append(id).Append("] ").Append(issue.Path).Append(": ").Append(issue.Message).Append('\n');
        }

        private static bool ParseWrapper(string text, string key, out List<object> elements, StringBuilder feedback)
        {
            elements = null;
            var json = Json.ExtractObject(text);
            if (json == null)
            {
                feedback.Append("- $: JSON 객체를 찾을 수 없다. 설명 없이 JSON 객체 하나만 출력해야 한다\n");
                return false;
            }

            object parsed;
            try
            {
                parsed = Json.Parse(json);
            }
            catch (JsonParseException e)
            {
                feedback.Append("- $: JSON 문법 오류: ").Append(e.Message).Append('\n');
                return false;
            }

            if (parsed is Dictionary<string, object> root && root.TryGetValue(key, out var arr) && arr is List<object> list)
            {
                elements = list;
                return true;
            }

            feedback.Append("- $: 최상위에 \"").Append(key).Append("\" 배열이 있어야 한다\n");
            return false;
        }

        private sealed class CountingClient : ILlmClient
        {
            private readonly ILlmClient _inner;
            public int Calls, InputTokens, OutputTokens;

            public CountingClient(ILlmClient inner) { _inner = inner; }

            public LlmResponse Complete(LlmRequest request)
            {
                var r = _inner.Complete(request);
                Calls++;
                InputTokens += r.InputTokens;
                OutputTokens += r.OutputTokens;
                return r;
            }
        }
    }
}
