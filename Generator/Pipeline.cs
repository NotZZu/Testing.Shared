using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Testing.Shared.Generator
{
    public sealed class LlmRequest
    {
        public string System;
        public string User;
        public string Stage;          // "design" | "plan"
        public string RequirementId;
        public int Attempt;           // 0 부터

        /// <summary>구조화 출력을 지원하는 서버에 넘길 JSON 스키마(직렬화된 글). 없으면 null.</summary>
        public string JsonSchema;

        /// <summary>이 호출에만 쓸 온도. null 이면 프로필 값을 쓴다.</summary>
        public double? Temperature;
    }

    public sealed class LlmResponse
    {
        public string Text;
        public int InputTokens;
        public int OutputTokens;
    }

    /// <summary>
    /// 모델 호출 추상화. 실제 구현(API, 로컬 서버)은 CLI 쪽에 두고, 이 모듈은 인터페이스만 안다.
    /// 구현은 네트워크 오류(429, 5xx)의 재시도를 자체적으로 처리하고, 끝내 실패하면 예외를 던진다.
    /// </summary>
    public interface ILlmClient
    {
        LlmResponse Complete(LlmRequest request);
    }

    public sealed class StageReport
    {
        public string Stage;
        public int Attempts;
        public bool Ok;
        public int InputTokens;
        public int OutputTokens;
        public string Json;                    // 통과한 응답의 JSON 본문
        public List<string> Feedbacks = new List<string>();   // 시도마다 검증이 돌려준 문제(통과하면 비어 있음)
    }

    public sealed class RequirementResult
    {
        public string RequirementId;
        public TcDesign Design;
        public ExecPlan Plan;
        public StageReport Design1 = new StageReport { Stage = "design" };
        public StageReport Plan2 = new StageReport { Stage = "plan" };
        /// <summary>repair 에서 끝내 고치지 못해 이전 case 를 그대로 둔 TC 순서.</summary>
        public List<int> Unrepaired = new List<int>();
    }

    public sealed class PipelineOptions
    {
        /// <summary>서식·검증 위반 시 다시 받는 최대 횟수(첫 시도 제외). 네트워크 재시도와는 별개다.</summary>
        public int MaxRetries = 2;

        /// <summary>응답 모양을 JSON 스키마로 강제한다(서버가 지원할 때). 이름 목록은 이번 요구사항의 카탈로그로 한정한다.</summary>
        public bool Structured;

        /// <summary>1단계 근거를 번호로 고르게 하고, 2단계 expect 근거는 TC 설계의 근거로 채운다.</summary>
        public bool EvidenceRefs;

        /// <summary>2단계를 TC 하나씩 부른다. 출력이 짧아져 작은 모델이 형식을 덜 틀린다.</summary>
        public bool PlanPerCase;

        /// <summary>TC 단위 2단계에서 case 앞에 reasoning(준비 순서와 확인할 값을 먼저 적는 칸)을 쓰게 한다.</summary>
        public bool Reasoning;

        /// <summary>
        /// 재시도 온도. 온도 0 으로 고정하면 피드백을 줘도 같은 답이 되풀이되는 경우가 있어,
        /// 지정하면 n 번째 재시도에 min(RetryTemperature × n, 1.0) 을 쓴다. null 이면 프로필 값을 그대로 쓴다.
        /// </summary>
        public double? RetryTemperature;

        /// <summary>지정하면 TC 단위 2단계에서 같은 실행의 검증 통과 case 를 예시로 보여 주고, 통과한 case 를 여기에 모은다.</summary>
        public ExampleBank Examples;

        /// <summary>TC 단위 2단계 프롬프트에 요구사항의 시험 진입점 분석(seams.json)을 넣는다.</summary>
        public bool SeamHints;
    }

    /// <summary>요구사항 1건을 1단계(TC 설계) → 2단계(실행 계획)로 처리한다.</summary>
    public static class GenerationPipeline
    {
        public static RequirementResult Run(ILlmClient client, RequirementInput req, ApiCatalog catalog,
            IList<string> targetClasses, bool designOnly, PipelineOptions options)
        {
            var result = new RequirementResult { RequirementId = req.Id };
            _retryTemperature = options.RetryTemperature;
            var evidence = options.EvidenceRefs ? EvidenceList.From(req.Stage1Corpus) : null;
            var schema1 = options.Structured ? Schemas.Stage1(req.Id, evidence) : null;

            // 1단계
            TcDesign design = null;
            var feedback = (string)null;
            for (var attempt = 0; attempt <= options.MaxRetries; attempt++)
            {
                var prompt = PromptBuilder.BuildStage1(req, feedback, evidence);
                var response = Call(client, prompt, "design", req.Id, attempt, result.Design1, schema1);

                string json = null;
                var vr = ParseAndValidate(response.Text, out var raw, parsed =>
                {
                    var pre = new ValidationResult();
                    ResponseNormalizer.SetRequirementId(parsed, req.Id);
                    ResponseNormalizer.ResolveEvidenceRefs(parsed, evidence, pre);
                    json = Json.ReSerialize(parsed);
                    var v = TcDesignValidator.Validate(parsed, req.Id, req.Stage1Corpus, out design);
                    pre.AddRange(v.Issues);
                    return pre;
                });

                if (vr.IsValid)
                {
                    result.Design1.Ok = true;
                    result.Design1.Json = json ?? raw;
                    result.Design = design;
                    break;
                }

                design = null;
                feedback = vr.ToFeedback();
                result.Design1.Feedbacks.Add(feedback);
            }

            if (!result.Design1.Ok || designOnly || targetClasses == null || targetClasses.Count == 0) return result;

            // 2단계: 근거 문구는 요구사항 표 또는 1단계에서 이미 확인된 문구에서만 인용할 수 있다.
            var corpus2 = new StringBuilder(req.RowText);
            foreach (var tc in design.TestCases) corpus2.Append('\n').Append(tc.EvidenceQuote);
            var classes = targetClasses.ToList();
            var catalogText = catalog.ToPromptText(targetClasses);
            if (!ContainsClass(catalogText, "FakeIntentSource") && NeedsFakeInput(targetClasses))
            {
                catalogText += catalog.ToPromptText(new[] { "FakeIntentSource" });
                classes.Add("FakeIntentSource");
            }

            var quotes = design.TestCases.Select(t => t.EvidenceQuote).ToList();
            if (options.PlanPerCase) RunPlanPerCase(client, req, catalog, classes, catalogText, corpus2.ToString(), design, quotes, options, result);
            else RunPlanWhole(client, req, catalog, classes, catalogText, corpus2.ToString(), design, quotes, options, result);
            return result;
        }

        private static void RunPlanWhole(ILlmClient client, RequirementInput req, ApiCatalog catalog, IList<string> classes, string catalogText,
            string corpus2, TcDesign design, IList<string> quotes, PipelineOptions options, RequirementResult result)
        {
            var schema2 = options.Structured ? Schemas.Stage2(req.Id, design.TestCases.Count, catalog, classes, options.EvidenceRefs) : null;
            string feedback = null;
            for (var attempt = 0; attempt <= options.MaxRetries; attempt++)
            {
                var prompt = PromptBuilder.BuildStage2(req, result.Design1.Json, catalogText, feedback, options.EvidenceRefs);
                var response = Call(client, prompt, "plan", req.Id, attempt, result.Plan2, schema2);

                ExecPlan plan = null;
                string json = null;
                var vr = ParseAndValidate(response.Text, out var raw, parsed =>
                {
                    ResponseNormalizer.SetRequirementId(parsed, req.Id);
                    ResponseNormalizer.FixVariableStrings(parsed);
                    ResponseNormalizer.RenameShadowedResults(parsed);
                    ResponseNormalizer.FixPatterns(parsed);
                    ResponseNormalizer.DropVoidResults(parsed, catalog);
                    if (options.EvidenceRefs) ResponseNormalizer.FillExpectEvidence(parsed, quotes);
                    json = Json.ReSerialize(parsed);
                    return ExecPlanValidator.Validate(parsed, req.Id, design.TestCases.Count, catalog, corpus2, out plan);
                });

                if (vr.IsValid)
                {
                    result.Plan2.Ok = true;
                    result.Plan2.Json = json ?? raw;
                    result.Plan = plan;
                    return;
                }

                feedback = vr.ToFeedback();
                result.Plan2.Feedbacks.Add(feedback);
            }
        }

        /// <summary>TC 하나씩 변환한다. 모든 TC 가 case 나 변환 불가로 통과해야 요구사항이 통과한다.</summary>
        private static void RunPlanPerCase(ILlmClient client, RequirementInput req, ApiCatalog catalog, IList<string> classes, string catalogText,
            string corpus2, TcDesign design, IList<string> quotes, PipelineOptions options, RequirementResult result)
        {
            var wrappedList = new List<Dictionary<string, object>>();
            for (var i = 0; i < design.TestCases.Count; i++)
            {
                var w = ConvertCase(client, req, catalog, classes, catalogText, corpus2, design, result.Design1.Json, quotes, options, result.Plan2, i, null);
                if (w == null) return;    // TC 하나라도 끝내 실패하면 요구사항은 실패
                wrappedList.Add(w);
            }
            MergeCases(req, catalog, corpus2, design, wrappedList, result);
        }

        /// <summary>TC 하나를 case(또는 변환 불가)로 바꾼다. 재시도를 다 써도 검증을 못 넘으면 null.</summary>
        private static Dictionary<string, object> ConvertCase(ILlmClient client, RequirementInput req, ApiCatalog catalog, IList<string> classes,
            string catalogText, string corpus2, TcDesign design, string designJson, IList<string> quotes, PipelineOptions options, StageReport report,
            int i, string initialFeedback, Dictionary<string, object> failedCase = null)
        {
            var feedback = initialFeedback;
            var failedExpects = failedCase != null ? ExpectSignature(failedCase) : null;
            for (var attempt = 0; attempt <= options.MaxRetries; attempt++)
            {
                // 변환 불가는 첫 시도에서만 고를 수 있다. 검증 오류를 받은 뒤에는 고쳐서 case 를 내야 한다.
                // 진입점 분석이 B2(Update 안에서 Time.deltaTime 을 읽음)가 아니면 measureDt 와 expectedMinus 를 스키마에서 뺀다.
                var allowDt = !(options.SeamHints && !string.IsNullOrEmpty(req.SeamClass) && req.SeamClass != "B2");
                var schema = options.Structured ? Schemas.Stage2Case(catalog, classes, options.EvidenceRefs, i, options.Reasoning, attempt == 0, allowDt,
                    options.SeamHints ? req.SeamMethods : null, options.SeamHints && req.SeamClass == "A",
                    options.SeamHints ? StaticOnlyOwners(req, catalog) : null) : null;
                var examples = options.Examples?.Find(classes, req.Id, i);
                var prompt = PromptBuilder.BuildStage2Case(req, designJson, i, design.TestCases[i].Title, catalogText, feedback, options.EvidenceRefs, options.Reasoning, options.Structured, examples, options.SeamHints, options.SeamHints ? SeamShapes(req, catalog) : null);
                var response = Call(client, prompt, "plan", req.Id + "#" + i, attempt, report, schema);

                Dictionary<string, object> wrapped = null;
                var firstTry = attempt == 0;
                var vr = ParseAndValidate(response.Text, out _, parsed =>
                {
                    var pre = new ValidationResult();
                    wrapped = ResponseNormalizer.WrapSingleCase(parsed, req.Id, i, pre);
                    if (wrapped == null) return pre;
                    ResponseNormalizer.DeclareMissingObjects(wrapped, catalog, classes);
                    ResponseNormalizer.EnsureLifecycle(wrapped, catalog);
                    ResponseNormalizer.EnsureInitCalls(wrapped, catalog, classes);
                    ResponseNormalizer.FixEnumStrings(wrapped, catalog);
                    ResponseNormalizer.FixVariableStrings(wrapped);
                    ResponseNormalizer.RenameShadowedResults(wrapped);
                    ResponseNormalizer.FixPatterns(wrapped);
                    ResponseNormalizer.DropVoidResults(wrapped, catalog);
                    ResponseNormalizer.AssumeTryCalls(wrapped, catalog);
                    if (initialFeedback != null) ResponseNormalizer.ExpectLogsSeenAtRuntime(wrapped, initialFeedback);
                    if (!firstTry && wrapped.ContainsKey("unconvertible"))
                    {
                        pre.Add("$.unconvertible", "재시도에서는 변환 불가로 바꿀 수 없다. 지적된 문제를 고쳐 case 를 출력한다");
                        return pre;
                    }
                    if (options.EvidenceRefs) ResponseNormalizer.FillExpectEvidence(wrapped, quotes);
                    var v = ExecPlanValidator.Validate(wrapped, req.Id, design.TestCases.Count, catalog, corpus2, out _);
                    pre.AddRange(v.Issues);
                    if (options.SeamHints) CheckEntryPoint(wrapped, req, pre, catalog);
                    CheckAssumeFields(wrapped, catalog, pre);
                    // 준비 단계를 바꿨으면 실제 값도 바뀔 수 있으므로 But was 를 따르라고 하지 않고 계산하라고 한다.
                    var newCase = wrapped.TryGetValue("cases", out var wc0) && wc0 is List<object> wcl0 ? wcl0.OfType<Dictionary<string, object>>().FirstOrDefault() : null;
                    var setupChanged = failedCase != null && newCase != null && SetupSignature(newCase) != SetupSignature(failedCase);
                    // 값 비교 실패(But was)일 때만 같은 확인을 거부한다. 예상하지 못한 로그 같은 실패는 확인이 맞을 수 있다.
                    // 준비 확인(assume)에서 멈춘 실패는 expect 까지 가지 않았으므로 expect 에 대한 거부를 하지 않는다.
                    var valueMismatch = initialFeedback != null && initialFeedback.Contains("But was") && !initialFeedback.Contains("준비 단계 확인 실패");
                    var sameExpect = valueMismatch && failedExpects != null && newCase != null && ExpectSignature(newCase) == failedExpects;
                    string fx = null, fw = null;
                    var repeated = valueMismatch && failedCase != null && RepeatsFailedExpected(wrapped, initialFeedback, out fx, out fw);
                    if ((sameExpect || repeated) && setupChanged)
                        pre.Add("cases[0].steps", "준비를 바꿨지만 기대값은 실행에서 이미 틀린 값" + (fx != null ? " " + fx : "") + " 그대로다. 바뀐 준비에서 나올 값을 카탈로그 설명의 계산식과 기본값으로 계산해 {\"expr\": \"식\"} 으로 쓴다");
                    else if (sameExpect)
                        pre.Add("cases[0].steps", "실행에서 실패한 case 와 같은 확인(expect)을 다시 썼다. 실패 메시지의 실제 값(But was)이 코드의 실제 동작이다. 그 값에 맞게 기대값이나 확인 방법을 바꾼다");
                    else if (repeated)
                        pre.Add("cases[0].steps", "실패 메시지의 Expected 값 " + fx + " 을 다시 기대했다. 실행에서 실제로 나온 값은 But was 의 " + fw + " 이다. 그 값(또는 그 값을 만드는 식)을 기대한다");
                    return pre;
                });

                if (vr.IsValid)
                {
                    foreach (var c in ((List<object>)wrapped["cases"]).OfType<Dictionary<string, object>>())
                        options.Examples?.Add(req.Id, i, c);
                    return wrapped;
                }

                feedback = (initialFeedback ?? "") + vr.ToFeedback();
                report.Feedbacks.Add("TC " + i + ": " + vr.ToFeedback());
            }
            return null;
        }

        /// <summary>
        /// 실제 값(But was)이 case 의 숫자 인자와 카탈로그 기본값(이름의 괄호 숫자, 예: ChopSeconds(2.5))의 나눗셈이나 곱셈으로 설명되면 그 식을 알려 준다.
        /// </summary>
        public static string RatioHint(Dictionary<string, object> prev, string message, ApiCatalog catalog)
        {
            if (prev == null || catalog == null || !(prev.TryGetValue("steps", out var st) && st is List<object> steps)) return "";
            var mb = System.Text.RegularExpressions.Regex.Match(message ?? "", @"But was:\s*(-?[0-9.]+(?:[eE][-+]?[0-9]+)?)");
            if (!mb.Success) return "";
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var w = double.Parse(mb.Groups[1].Value, inv);
            if (Math.Abs(w) < 1e-6) return "";
            var args = new List<(string where, double v)>();
            var classes = new HashSet<string>();
            foreach (var x in steps.OfType<Dictionary<string, object>>())
            {
                if (x.TryGetValue("type", out var t) && t is string tn) classes.Add(tn);
                if (x.TryGetValue("args", out var av) && av is List<object> al && x.TryGetValue("method", out var mv))
                    foreach (var a in al) if (a is double d && Math.Abs(d) > 1e-9) args.Add((mv + " 의 인자", d));
                if (x.TryGetValue("fields", out var fv) && fv is Dictionary<string, object> fd)
                    foreach (var kv in fd) if (kv.Value is double d2 && Math.Abs(d2) > 1e-9) args.Add((kv.Key, d2));
            }
            var consts = new List<(string name, double v)>();
            foreach (var cls in classes)
                foreach (var c in catalog.Chain(cls))
                    foreach (var m in c.Members)
                        foreach (System.Text.RegularExpressions.Match k in System.Text.RegularExpressions.Regex.Matches(m.Name ?? "", @"([A-Za-z_][A-Za-z0-9_]*)\((-?[0-9.]+)\)"))
                            if (double.TryParse(k.Groups[2].Value, System.Globalization.NumberStyles.Float, inv, out var kvv) && Math.Abs(kvv) > 1e-9)
                                consts.Add((c.Name + "." + k.Groups[1].Value + " 기본값", kvv));
            foreach (var a in args)
                foreach (var k in consts)
                {
                    // 정한 필드가 기본값을 덮었으면 그 기본값은 쓰지 않는다
                    if (args.Any(o => k.name.Contains("." + o.where + " ")) ) continue;
                    if (Math.Abs(a.v / k.v - w) < 1e-3)
                        return "해석: 실제 값 " + w.ToString(inv) + " 은 " + a.v.ToString(inv) + " / " + k.v.ToString(inv) + " 이다(" + a.where + " ÷ " + k.name
                               + "). expected 를 {\"expr\": \"" + a.v.ToString(inv) + " / " + k.v.ToString(inv) + "\"} 로 쓴다.\n";
                    if (Math.Abs(a.v * k.v - w) < 1e-3)
                        return "해석: 실제 값 " + w.ToString(inv) + " 은 " + a.v.ToString(inv) + " * " + k.v.ToString(inv) + " 이다(" + a.where + " × " + k.name
                               + "). expected 를 {\"expr\": \"" + a.v.ToString(inv) + " * " + k.v.ToString(inv) + "\"} 로 쓴다.\n";
                }
            return "";
        }

        /// <summary>실패한 case 가 부르고 읽은 멤버의 카탈로그 설명과 사전 상태. 실행 실패의 원인(재료가 없으면 0 등)이 대개 여기 적혀 있다.</summary>
        public static string NotesHint(Dictionary<string, object> prev, ApiCatalog catalog)
        {
            if (prev == null || catalog == null || !(prev.TryGetValue("steps", out var st) && st is List<object> steps)) return "";
            var types = new Dictionary<string, string>();
            var lines = new List<string>();
            foreach (var x in steps.OfType<Dictionary<string, object>>())
            {
                var op = x.TryGetValue("op", out var o) ? o as string : null;
                if (op == "create" && x.TryGetValue("as", out var a) && a is string an && x.TryGetValue("type", out var t) && t is string tn) types[an] = tn;
                string target = null, name = null;
                if (op == "call" || op == "invokePrivate") { target = x.TryGetValue("target", out var tg) ? tg as string : null; name = x.TryGetValue("method", out var mv) ? mv as string : null; }
                else if ((op == "expect" || op == "assume") && x.TryGetValue("actual", out var ac) && ac is Dictionary<string, object> ad)
                { target = ad.TryGetValue("target", out var tg) ? tg as string : null; name = ad.TryGetValue("member", out var mv) ? mv as string : null; }
                if (target == null || name == null || !types.TryGetValue(target, out var cls)) continue;
                var m = catalog.FindMember(cls, name);
                if (m == null) continue;
                var parts = new List<string>();
                if (!string.IsNullOrEmpty(m.Note)) parts.Add(m.Note);
                parts.AddRange(m.NeedsState.Select(n => "사전 상태: " + n.Describe + " (" + string.Join(" 또는 ", n.Via.Select(v => v.Label)) + ")"));
                if (parts.Count == 0) continue;
                var line = "- " + cls + "." + name + ": " + string.Join(" / ", parts);
                if (!lines.Contains(line)) lines.Add(line);
            }
            // 설명이 가리키는 다른 멤버(예: TryPlace 설명의 CanAccept, CanAccept 설명의 CanChop)의 설명도 한 단계 따라가 붙인다.
            var mentioned = new List<string>();
            foreach (var line in lines.ToList())
                foreach (System.Text.RegularExpressions.Match w in System.Text.RegularExpressions.Regex.Matches(line.Substring(line.IndexOf(':') + 1), @"[A-Z][A-Za-z0-9]+"))
                    foreach (var cls in types.Values.Distinct())
                    {
                        var m2 = catalog.FindMember(cls, w.Value);
                        if (m2 == null) continue;
                        var parts2 = new List<string>();
                        if (!string.IsNullOrEmpty(m2.Note)) parts2.Add(m2.Note);
                        if (parts2.Count == 0) continue;
                        var l2 = "- " + cls + "." + w.Value + ": " + string.Join(" / ", parts2);
                        if (!lines.Contains(l2) && !mentioned.Contains(l2)) mentioned.Add(l2);
                    }
            lines.AddRange(mentioned.Take(6));
            return lines.Count == 0 ? "" : "실패한 case 가 쓴 멤버의 카탈로그 설명(실패 원인은 대개 여기 있다):\n" + string.Join("\n", lines) + "\n";
        }

        /// <summary>
        /// 실패한 case 가 '시작값 - dt' 를 기대했을 때, 실패 메시지의 Expected 와 But was 로 실제 동작을 풀어 알려 준다.
        /// dt = 시작값 - Expected. But was 가 시작값이나 0 이면 고정, But was + dt 가 정수에 가까우면 그 값으로 다시 채워진 뒤 줄어든 것이다.
        /// </summary>
        public static string DtHint(Dictionary<string, object> prev, string message)
        {
            if (prev == null || !(prev.TryGetValue("steps", out var st) && st is List<object> steps)) return "";
            var em = steps.OfType<Dictionary<string, object>>()
                .Select(x => x.TryGetValue("expectedMinus", out var v) ? v as Dictionary<string, object> : null).FirstOrDefault(x => x != null);
            var me = System.Text.RegularExpressions.Regex.Match(message ?? "", @"Expected:\s*(-?[0-9.]+(?:[eE][-+]?[0-9]+)?)");
            var mb = System.Text.RegularExpressions.Regex.Match(message ?? "", @"But was:\s*(-?[0-9.]+(?:[eE][-+]?[0-9]+)?)");
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (!me.Success || !mb.Success) return "";
            var e = double.Parse(me.Groups[1].Value, inv);
            var w = double.Parse(mb.Groups[1].Value, inv);
            if (em == null || !(em.TryGetValue("value", out var sv) && sv is double start))
            {
                // dt 를 잰 case 인데 기대값을 숫자로 적은 경우: 실제 값이 정수 K 보다 조금 작으면 K 에서 dt 만큼 줄어든 값으로 본다.
                var measured = steps.OfType<Dictionary<string, object>>().Any(x => (x.TryGetValue("op", out var o) ? o as string : null) == "measureDt");
                var kk = Math.Ceiling(w);
                if (measured && kk != 0 && kk - w > 0 && kk - w < 0.5)
                    return "해석: 실제 값 " + w.ToString(inv) + " 은 " + kk.ToString(inv) + " - dt 로 보인다. 값이 " + kk.ToString(inv)
                           + " 으로 (다시) 채워진 뒤 dt 만큼 줄었다. expectedMinus 의 value 를 " + kk.ToString(inv) + " 으로 쓴다. 그 값이 카탈로그의 어떤 필드(최대값, 기본값)인지 찾아 시험 이름에 반영한다.\n";
                return "";
            }
            var dt = start - e;
            if (Math.Abs(w - start) < 1e-3 || Math.Abs(w) < 1e-3)
                return "해석: 실패한 case 는 '" + start.ToString(inv) + " - dt' 를 기대했지만 실제 값은 " + w.ToString(inv) + " 에서 바뀌지 않았다. 이 상황에서 값은 고정된다. "
                       + "expectedMinus 를 쓰지 말고 is 를 equal, expected 를 " + w.ToString(inv) + " 으로 쓴다.\n";
            var k = w + dt;
            if (dt > 0 && dt < 1 && Math.Abs(k - Math.Round(k)) < 0.01)
                return "해석: 실제 값 " + w.ToString(inv) + " 은 " + Math.Round(k).ToString(inv) + " - dt 다. 값이 " + Math.Round(k).ToString(inv)
                       + " 으로 다시 채워진 뒤 dt 만큼 줄었다. expectedMinus 의 value 를 " + Math.Round(k).ToString(inv) + " 으로 쓴다. 그 값이 카탈로그의 어떤 필드(최대값, 기본값)인지 찾아 시험 이름에 반영한다.\n";
            return "해석: 실패한 case 는 '" + start.ToString(inv) + " - dt' 를 기대했지만 실제 값은 " + w.ToString(inv) + " 이었다. 카탈로그 설명으로 이 값이 나오는 이유를 찾아 기대값을 고친다.\n";
        }

        /// <summary>
        /// 고친 case 의 expect 기대값이 실행 실패 메시지의 Expected 값과 같은지(실패한 값을 숫자로 옮겨 적기만 한 경우).
        /// </summary>
        public static bool RepeatsFailedExpected(Dictionary<string, object> wrapped, string message, out string expectedText, out string butWasText)
        {
            expectedText = butWasText = null;
            if (string.IsNullOrEmpty(message)) return false;
            var me = System.Text.RegularExpressions.Regex.Match(message, @"Expected:\s*(-?[0-9.]+(?:[eE][-+]?[0-9]+)?|True|False)f?");
            var mb = System.Text.RegularExpressions.Regex.Match(message, @"But was:\s*(-?[0-9.]+(?:[eE][-+]?[0-9]+)?|True|False)f?");
            if (!me.Success || !mb.Success) return false;
            expectedText = me.Groups[1].Value; butWasText = mb.Groups[1].Value;
            if (expectedText == butWasText) return false;
            var isBool = expectedText == "True" || expectedText == "False";
            double.TryParse(expectedText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ev);
            if (!(wrapped.TryGetValue("cases", out var cs) && cs is List<object> cases)) return false;
            foreach (var c in cases.OfType<Dictionary<string, object>>())
            {
                if (!(c.TryGetValue("steps", out var st) && st is List<object> steps)) continue;
                foreach (var x in steps.OfType<Dictionary<string, object>>())
                {
                    if ((x.TryGetValue("op", out var o) ? o as string : null) != "expect") continue;
                    // '시작값 - dt' 로 다시 쓴 같은 기대: 시작값 - Expected 가 한 프레임 dt(0~1) 범위면 같은 값이다.
                    if (!isBool && x.TryGetValue("expectedMinus", out var emv) && emv is Dictionary<string, object> emd
                        && emd.TryGetValue("value", out var sv2) && sv2 is double sd && sd - ev > 0 && sd - ev < 1) return true;
                    if (!x.TryGetValue("expected", out var v)) continue;
                    if (isBool && v is bool b && b == (expectedText == "True")) return true;
                    if (!isBool && v is double d && Math.Abs(d - ev) < 1e-3) return true;
                }
            }
            return false;
        }

        /// <summary>case 의 expect, assume 이 아닌 준비 단계를 이어 붙인 것. 준비를 바꿨는지 비교하는 데 쓴다.</summary>
        private static string SetupSignature(Dictionary<string, object> c)
        {
            if (!(c.TryGetValue("steps", out var st) && st is List<object> steps)) return "";
            return string.Join("|", steps.OfType<Dictionary<string, object>>()
                .Where(x => { var op = x.TryGetValue("op", out var o) ? o as string : null; return op != "expect" && op != "assume"; })
                .Select(x => Json.ReSerialize(x.Where(kv => kv.Key != "as").ToDictionary(kv => kv.Key, kv => kv.Value))));
        }

        /// <summary>case 의 expect 들을 근거를 뺀 글로 이어 붙인 것. 실행에서 실패한 case 와 같은 확인인지 비교하는 데 쓴다.</summary>
        private static string ExpectSignature(Dictionary<string, object> c)
        {
            if (!(c.TryGetValue("steps", out var st) && st is List<object> steps)) return "";
            var parts = steps.OfType<Dictionary<string, object>>()
                .Where(x => (x.TryGetValue("op", out var o) ? o as string : null) == "expect")
                .Select(x => Json.ReSerialize(x.Where(kv => kv.Key != "evidence").ToDictionary(kv => kv.Key, kv => kv.Value)));
            return string.Join("|", parts);
        }

        private static void MergeCases(RequirementInput req, ApiCatalog catalog, string corpus2, TcDesign design,
            IList<Dictionary<string, object>> wrappedList, RequirementResult result)
        {
            var cases = new List<object>();
            var unconvertible = new List<object>();
            var names = new HashSet<string>();
            foreach (var wrapped in wrappedList)
            {
                foreach (var c in ((List<object>)wrapped["cases"]).OfType<Dictionary<string, object>>())
                {
                    // 다른 TC 를 따로 불렀으니 이름이 겹칠 수 있다. 겹치면 뒤에 순서를 붙인다(의미는 바뀌지 않는다).
                    var name = c["name"] as string;
                    var idx = c.TryGetValue("designIndex", out var di) && di is double d ? (int)d : cases.Count;
                    if (name != null && !names.Add(name)) { name = name + "_" + idx; names.Add(name); c["name"] = name; }
                    cases.Add(c);
                }
                if (wrapped.TryGetValue("unconvertible", out var u) && u is List<object> ul) unconvertible.AddRange(ul);
            }

            var plan = new Dictionary<string, object> { { "requirementId", req.Id }, { "cases", cases } };
            if (unconvertible.Count > 0) plan["unconvertible"] = unconvertible;
            var final = ExecPlanValidator.Validate(plan, req.Id, design.TestCases.Count, catalog, corpus2, out var merged);
            if (!final.IsValid)
            {
                result.Plan2.Feedbacks.Add("합친 계획: " + final.ToFeedback());
                return;
            }

            result.Plan2.Ok = true;
            result.Plan2.Json = Json.ReSerialize(plan);
            result.Plan = merged;
        }

        /// <summary>
        /// 실행 결과로 고치기: Unity 에서 실패한 case 만 실패 메시지를 피드백으로 주고 다시 만든다. 나머지 case 는 그대로 둔다.
        /// failures 는 TC 순서(designIndex) → 실패 메시지. 다시 만든 case 도 검증기를 다시 통과해야 한다.
        /// </summary>
        public static RequirementResult Repair(ILlmClient client, RequirementInput req, ApiCatalog catalog, IList<string> targetClasses,
            string designJson, string planJson, IDictionary<int, string> failures, PipelineOptions options)
        {
            var result = new RequirementResult { RequirementId = req.Id };
            _retryTemperature = options.RetryTemperature;
            var dv = TcDesignValidator.Validate(Json.Parse(designJson), req.Id, req.Stage1Corpus, out var design);
            if (!dv.IsValid) { result.Design1.Feedbacks.Add(dv.ToFeedback()); return result; }
            result.Design1.Ok = true; result.Design1.Json = designJson; result.Design = design;

            var corpus2 = new StringBuilder(req.RowText);
            foreach (var tc in design.TestCases) corpus2.Append('\n').Append(tc.EvidenceQuote);
            var classes = targetClasses.ToList();
            var catalogText = catalog.ToPromptText(targetClasses);
            if (!ContainsClass(catalogText, "FakeIntentSource") && NeedsFakeInput(targetClasses))
            {
                catalogText += catalog.ToPromptText(new[] { "FakeIntentSource" });
                classes.Add("FakeIntentSource");
            }
            var quotes = design.TestCases.Select(t => t.EvidenceQuote).ToList();

            var old = (Dictionary<string, object>)Json.Parse(planJson);
            var oldCases = ((List<object>)old["cases"]).OfType<Dictionary<string, object>>().ToList();
            var oldUnc = old.TryGetValue("unconvertible", out var ou) && ou is List<object> oul ? oul.OfType<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();

            var wrappedList = new List<Dictionary<string, object>>();
            for (var i = 0; i < design.TestCases.Count; i++)
            {
                var prev = oldCases.FirstOrDefault(c => c.TryGetValue("designIndex", out var di) && di is double d && (int)d == i);
                if (!failures.TryGetValue(i, out var message))
                {
                    var keep = new Dictionary<string, object> { { "requirementId", req.Id }, { "cases", new List<object>() } };
                    if (prev != null) ((List<object>)keep["cases"]).Add(prev);
                    else
                    {
                        var u = oldUnc.FirstOrDefault(x => x.TryGetValue("designIndex", out var di) && di is double d && (int)d == i);
                        if (u == null) continue;
                        keep["unconvertible"] = new List<object> { u };
                    }
                    wrappedList.Add(keep);
                    continue;
                }

                var fb = "Unity EditMode 에서 실제로 실행한 결과 이 TC 의 case 가 실패했다.\n실패 메시지: " + message.Trim() + "\n"
                         + (prev != null ? "실패한 case: " + Json.ReSerialize(prev) + "\n" : "")
                         + "카탈로그 설명(초기값, 고정, Dispose 등)을 다시 읽고 원인을 고친 case 를 출력한다. 기대값은 코드가 실제로 내는 값이어야 한다.\n"
                         + DtHint(prev, message) + RatioHint(prev, message, catalog) + NotesHint(prev, catalog);
                var w = ConvertCase(client, req, catalog, classes, catalogText, corpus2.ToString(), design, designJson, quotes, options, result.Plan2, i, fb, prev);
                if (w == null)
                {
                    // 못 고친 TC 는 이전 case 를 그대로 둔다. 고친 TC 는 잃지 않고 다음 repair 에서 이 TC 만 다시 한다.
                    if (prev == null) return result;
                    result.Unrepaired.Add(i);
                    w = new Dictionary<string, object> { { "requirementId", req.Id }, { "cases", new List<object> { prev } } };
                }
                wrappedList.Add(w);
            }
            MergeCases(req, catalog, corpus2.ToString(), design, wrappedList, result);
            return result;
        }

        /// <summary>
        /// assume 으로 참이길 바라는 호출 결과가 그 객체의 공개 필드를 읽는데(카탈로그 설명에 필드 이름이 있음) 그 필드를 정하지 않은 경우.
        /// 데이터 객체는 만들면 기본값이라 준비 확인이 늘 어긋난다(예: Choppable 기본 false 인데 CanChop 이 참이길 바람).
        /// </summary>
        public static void CheckAssumeFields(Dictionary<string, object> wrapped, ApiCatalog catalog, ValidationResult issues)
        {
            if (catalog == null || !(wrapped.TryGetValue("cases", out var cs) && cs is List<object> cases)) return;
            foreach (var c in cases.OfType<Dictionary<string, object>>())
            {
                if (!(c.TryGetValue("steps", out var st) && st is List<object> steps)) continue;
                var types = new Dictionary<string, string>();
                var setFields = new Dictionary<string, HashSet<string>>();
                var results = new Dictionary<string, (string target, string method)>();
                for (var i = 0; i < steps.Count; i++)
                {
                    var x = steps[i] as Dictionary<string, object>;
                    if (x == null) continue;
                    var op = x.TryGetValue("op", out var o) ? o as string : null;
                    var target = x.TryGetValue("target", out var tg) ? tg as string : null;
                    if (op == "create" && x.TryGetValue("as", out var a) && a is string an && x.TryGetValue("type", out var t) && t is string tn)
                    {
                        types[an] = tn;
                        setFields[an] = new HashSet<string>(x.TryGetValue("fields", out var f) && f is Dictionary<string, object> fd ? fd.Keys : Enumerable.Empty<string>());
                    }
                    if (op == "setField" && target != null && x.TryGetValue("field", out var fv) && fv is string fs && setFields.TryGetValue(target, out var sf0)) sf0.Add(fs);
                    if ((op == "call" || op == "invokePrivate") && target != null && x.TryGetValue("as", out var rv) && rv is string rn && x.TryGetValue("method", out var mv) && mv is string mn)
                        results[rn] = (target, mn);
                    if (op != "assume" || !(x.TryGetValue("actual", out var ac) && ac is Dictionary<string, object> ad)) continue;
                    var isTrue = x.TryGetValue("is", out var iv) && iv as string == "true";
                    if (!isTrue || !(ad.TryGetValue("target", out var at) && at is string atn) || ad.ContainsKey("member") || !results.TryGetValue(atn, out var call)) continue;
                    if (!types.TryGetValue(call.target, out var cls) || !setFields.TryGetValue(call.target, out var sf)) continue;
                    var m = catalog.FindMember(cls, call.method);
                    if (m == null || string.IsNullOrEmpty(m.Note)) continue;
                    foreach (System.Text.RegularExpressions.Match w in System.Text.RegularExpressions.Regex.Matches(m.Note, @"[A-Z][A-Za-z0-9]+"))
                    {
                        var fm = catalog.FindMember(cls, w.Value);
                        if (fm == null || fm.MemberKind != "field" || !fm.IsPublic || sf.Contains(w.Value)) continue;
                        issues.Add("cases[0].steps[" + i + "]", call.target + "." + call.method + " 가 참이길 assume 하지만 이 메서드는 " + w.Value + " 를 읽는다(카탈로그: " + m.Note
                            + "). " + call.target + " 를 만드는 create 의 fields 로 " + w.Value + " 를 정한다. 만들면 모든 필드는 기본값이다" + (string.IsNullOrEmpty(fm.Note) ? "" : "(" + fm.Note + ")"));
                        break;
                    }
                }
            }
        }

        /// <summary>진입점 메서드마다 그 메서드를 부르는 단계의 모양. 공개 여부와 static 에 맞춰 call 이나 invokePrivate 를 고른다.</summary>
        public static string SeamShapes(RequirementInput req, ApiCatalog catalog)
        {
            if (req.SeamMethods == null || catalog == null) return null;
            var sb = new StringBuilder();
            foreach (var sm in req.SeamMethods)
            {
                var parts = sm.Split('.');
                var m = parts.Length == 2 ? catalog.FindMember(parts[0], parts[1]) : null;
                if (m == null || m.MemberKind != "method") continue;
                var op = m.IsPublic ? "call" : "invokePrivate";
                var head = m.Signature.Split('(')[0].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                var returnsValue = head.Length >= 2 && head[head.Length - 2] != "void";
                var var0 = char.ToLowerInvariant(parts[0][0]) + parts[0].Substring(1);
                sb.Append("- ").Append(m.Signature).Append(": {\"op\":\"").Append(op).Append('"')
                  .Append(m.IsStatic ? ",\"static\":true,\"type\":\"" + parts[0] + "\"" : ",\"target\":\"" + var0 + "\"")
                  .Append(",\"method\":\"").Append(parts[1]).Append("\",\"args\":[...]")
                  .Append(returnsValue ? ",\"as\":\"result\"" : "").Append('}')
                  .Append(m.IsStatic ? " (static 이라 객체를 만들지 않는다)" : "").Append('\n');
            }
            return sb.Length == 0 ? null : sb.ToString();
        }

        /// <summary>진입점이 모두 정적 메서드면 그 클래스들(객체를 만들 필요가 없는 순수 계산). 아니면 빈 목록.</summary>
        private static List<string> StaticOnlyOwners(RequirementInput req, ApiCatalog catalog)
        {
            var owners = new List<string>();
            if (req.SeamMethods == null || req.SeamMethods.Count == 0) return owners;
            foreach (var sm in req.SeamMethods)
            {
                var parts = sm.Split('.');
                var m = parts.Length == 2 ? catalog.FindMember(parts[0], parts[1]) : null;
                if (m == null || m.MemberKind != "method" || !m.IsStatic) return new List<string>();
                if (!owners.Contains(parts[0])) owners.Add(parts[0]);
            }
            return owners;
        }

        /// <summary>
        /// 진입점 분석이 있는 요구사항은 그 진입점 메서드를 하나 이상 불러야 한다.
        /// 엉뚱한 메서드만 부르고 값만 확인하는 계획(요구사항과 상관없는 시험)을 거른다.
        /// </summary>
        private static void CheckEntryPoint(Dictionary<string, object> plan, RequirementInput req, ValidationResult issues, ApiCatalog catalog = null)
        {
            if (req.SeamMethods == null || req.SeamMethods.Count == 0) return;
            var names = new HashSet<string>(req.SeamMethods.Select(m => m.Split('.').Last()));
            if (!(plan.TryGetValue("cases", out var cs) && cs is List<object> cases)) return;
            foreach (var c in cases.OfType<Dictionary<string, object>>())
            {
                var steps = c.TryGetValue("steps", out var st) ? st as List<object> : null;
                var calls = steps?.OfType<Dictionary<string, object>>()
                    .Where(x => x.TryGetValue("op", out var op) && (op as string == "call" || op as string == "invokePrivate"))
                    .Select(x => x.TryGetValue("method", out var m) ? m as string : null) ?? Enumerable.Empty<string>();
                if (!calls.Any(names.Contains))
                    issues.Add("cases[0].steps", "이 요구사항의 시험 진입점(" + string.Join(", ", req.SeamMethods) + ") 중 하나를 call 이나 invokePrivate 로 불러 그 결과를 확인해야 한다"
                        + (catalog != null && SeamShapes(req, catalog) is string shapes ? ". 모양:\n" + shapes.TrimEnd() : ""));
            }
        }

        [ThreadStatic] private static double? _retryTemperature;

        private static LlmResponse Call(ILlmClient client, PromptBuilder.Prompt prompt, string stage, string id, int attempt, StageReport report,
            string schema = null)
        {
            double? temperature = null;
            if (attempt > 0 && _retryTemperature.HasValue) temperature = Math.Min(_retryTemperature.Value * attempt, 1.0);
            var response = client.Complete(new LlmRequest
            {
                System = prompt.System, User = prompt.User, Stage = stage, RequirementId = id, Attempt = attempt, JsonSchema = schema,
                Temperature = temperature,
            });

            report.Attempts++;
            report.InputTokens += response.InputTokens;
            report.OutputTokens += response.OutputTokens;
            return response;
        }

        private static ValidationResult ParseAndValidate(string text, out string json, Func<object, ValidationResult> validate)
        {
            json = Json.ExtractObject(text);
            var vr = new ValidationResult();
            if (json == null)
            {
                vr.Add("$", "JSON 객체를 찾을 수 없다. 설명 없이 JSON 객체 하나만 출력해야 한다");
                return vr;
            }

            object parsed;
            try
            {
                parsed = Json.Parse(json);
            }
            catch (JsonParseException e)
            {
                vr.Add("$", "JSON 문법 오류: " + e.Message);
                return vr;
            }

            return validate(parsed);
        }

        private static bool ContainsClass(string catalogText, string name) => catalogText.Contains("## " + name + " ");

        private static bool NeedsFakeInput(IList<string> targetClasses)
        {
            foreach (var c in targetClasses)
                if (c == "PlayerDropThrow" || c == "PlayerInteraction" || c == "PlayerCharacter") return true;
            return false;
        }
    }
}
