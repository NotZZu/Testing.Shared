using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Testing.Shared.Generator
{
    /// <summary>
    /// 1단계 근거 목록. 명세 본문을 줄 단위로 나눠 번호(E1, E2, ...)를 붙인다.
    /// 작은 모델은 긴 문구를 글자 그대로 옮기다 자주 틀리므로, 번호만 고르게 하고 문구는 코드가 채운다.
    /// 채운 문구는 본문의 한 줄 그대로라 기존 검증(본문에 있는 문구인가)을 그대로 통과한다.
    /// </summary>
    public sealed class EvidenceList
    {
        public readonly List<string> Units = new List<string>();

        /// <summary>프롬프트에 보여 줄 원래 줄(표의 | 구분 유지). Units 와 같은 순서.</summary>
        public readonly List<string> Display = new List<string>();

        public static EvidenceList From(string corpus)
        {
            var list = new EvidenceList();
            var seen = new HashSet<string>();
            foreach (var raw in (corpus ?? "").Split('\n'))
            {
                var line = Clean(raw);
                if (line.Length < 2) continue;                       // 빈 줄
                if (Regex.IsMatch(line, @"^[-:\s]+$")) continue;     // 표 구분선
                if (Regex.IsMatch(line, @"^\d+(\.\d+)*\.?\s*\S{0,12}$") && !line.Contains(' ')) continue;
                if (!seen.Add(line)) continue;
                list.Units.Add(line);
                list.Display.Add(raw.Trim());
            }
            return list;
        }

        /// <summary>표 구분선과 마크다운 강조를 걷어 낸 한 줄. SpecText.Normalize 와 같은 규칙이라 원문 대조가 맞는다.</summary>
        private static string Clean(string raw) => SpecText.Normalize(raw.Replace("#", " ")).Trim();

        public string PromptText()
        {
            var sb = new StringBuilder();
            for (var i = 0; i < Units.Count; i++) sb.Append("[E").Append(i + 1).Append("] ").Append(Display[i]).Append('\n');
            return sb.ToString();
        }

        public List<string> RefNames() => Enumerable.Range(1, Units.Count).Select(i => "E" + i).ToList();

        public bool TryResolve(string reference, out string text)
        {
            text = null;
            if (reference == null) return false;
            var m = Regex.Match(reference.Trim(), @"^\[?E(\d+)\]?$");
            if (!m.Success) return false;
            var i = int.Parse(m.Groups[1].Value) - 1;
            if (i < 0 || i >= Units.Count) return false;
            text = Units[i];
            return true;
        }
    }

    /// <summary>
    /// 모델 응답을 검증 전에 정리하는 단계. 의미가 바뀌지 않는 보정만 한다.
    /// 근거 번호를 문구로 바꾸고, 생략한 근거를 TC 설계의 근거로 채우고, 코드가 이미 아는 값(ID, TC 순서)을 넣는다.
    /// </summary>
    public static class ResponseNormalizer
    {
        /// <summary>1단계: evidence.ref 를 evidence.quote 로 바꾼다. 잘못된 번호는 issues 에 담는다.</summary>
        public static void ResolveEvidenceRefs(object parsed, EvidenceList evidence, ValidationResult issues)
        {
            var root = parsed as Dictionary<string, object>;
            if (root == null || evidence == null) return;
            if (!(root.TryGetValue("testCases", out var tcs) && tcs is List<object> list)) return;

            for (var i = 0; i < list.Count; i++)
            {
                var tc = list[i] as Dictionary<string, object>;
                if (tc == null || !(tc.TryGetValue("evidence", out var ev) && ev is Dictionary<string, object> eo)) continue;
                if (!eo.TryGetValue("ref", out var r)) continue;

                if (r is string rs && evidence.TryResolve(rs, out var text))
                {
                    eo.Remove("ref");
                    eo["quote"] = text;
                }
                else
                {
                    issues.Add("testCases[" + i + "].evidence.ref", "근거 목록에 없는 번호다: " + (r ?? "null") + ". [E1] 같은 목록 번호 중 하나를 쓴다");
                    eo.Remove("ref");
                    eo["quote"] = "";
                }
            }
        }

        /// <summary>requirementId 를 요청한 ID 로 맞춘다. 요구사항 한 건씩 부르는 경우에만 쓴다(묶음 호출은 ID 로 결과를 나누므로 쓰지 않는다).</summary>
        public static void SetRequirementId(object parsed, string id)
        {
            if (parsed is Dictionary<string, object> root) root["requirementId"] = id;
        }

        /// <summary>2단계: evidence 가 없는 expect 에 그 case 가 가리키는 TC 설계의 근거를 넣는다.</summary>
        public static void FillExpectEvidence(object parsed, IList<string> designQuotes)
        {
            var root = parsed as Dictionary<string, object>;
            if (root == null || designQuotes == null || designQuotes.Count == 0) return;
            if (!(root.TryGetValue("cases", out var cs) && cs is List<object> cases)) return;

            foreach (var c in cases.OfType<Dictionary<string, object>>())
            {
                var idx = c.TryGetValue("designIndex", out var di) && di is double d && d >= 0 && d < designQuotes.Count ? (int)d : -1;
                if (idx < 0 && designQuotes.Count == 1) idx = 0;
                if (idx < 0) continue;
                if (!(c.TryGetValue("steps", out var st) && st is List<object> steps)) continue;
                foreach (var s in steps.OfType<Dictionary<string, object>>())
                    if (s.TryGetValue("op", out var op) && (op as string) == "expect" && !s.ContainsKey("evidence"))
                        s["evidence"] = designQuotes[idx];
            }
        }

        /// <summary>
        /// TC 하나씩 변환한 응답({"case": {...}} 또는 {"unconvertible": "사유"})을 일반 실행 계획 모양으로 감싼다.
        /// 모양이 둘 다 아니면 null 과 함께 issues 에 문제를 담는다.
        /// </summary>
        public static Dictionary<string, object> WrapSingleCase(object parsed, string requirementId, int designIndex, ValidationResult issues)
        {
            var root = parsed as Dictionary<string, object>;
            if (root == null) { issues.Add("$", "객체여야 한다"); return null; }

            var plan = new Dictionary<string, object> { { "requirementId", requirementId }, { "cases", new List<object>() } };
            if (root.TryGetValue("case", out var cv) && cv is Dictionary<string, object> co)
            {
                co["designIndex"] = (double)designIndex;
                ((List<object>)plan["cases"]).Add(co);
                foreach (var k in root.Keys.Where(k => k != "case" && k != "reasoning")) issues.Add("$." + k, "허용되지 않는 키다. case 하나만 출력한다");
                return plan;
            }

            if (root.TryGetValue("unconvertible", out var uv))
            {
                var reason = uv as string ?? (uv as Dictionary<string, object>)?.Where(kv => kv.Key == "reason").Select(kv => kv.Value as string).FirstOrDefault();
                if (string.IsNullOrWhiteSpace(reason)) { issues.Add("$.unconvertible", "변환 불가 사유 문장이 필요하다"); return null; }
                plan["unconvertible"] = new List<object> { new Dictionary<string, object> { { "designIndex", (double)designIndex }, { "reason", reason } } };
                return plan;
            }

            issues.Add("$", "{\"case\": {...}} 또는 {\"unconvertible\": \"사유\"} 중 하나여야 한다");
            return null;
        }
    }

    /// <summary>
    /// 로컬 서버의 구조화 출력(JSON 스키마)에 넘길 스키마. 서버는 이 스키마를 벗어나는 토큰을 만들지 않는다.
    /// 이름 목록(클래스, 메서드, 필드)은 이번 요구사항의 카탈로그에서만 뽑아, 없는 이름이 나올 수 없게 한다.
    /// 스키마가 못 거르는 규칙(순서, 변수 정의 여부 등)은 그대로 검증기가 거른다.
    /// </summary>
    public static class Schemas
    {
        private static Dictionary<string, object> O(params object[] kv)
        {
            var d = new Dictionary<string, object>();
            for (var i = 0; i + 1 < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }

        private static List<object> L(IEnumerable<string> items) => items.Cast<object>().ToList();
        // 작은 모델이 문자열 안에서 같은 말을 끝없이 되풀이하는 일이 있어 모든 문자열에 길이 상한을 둔다.
        private static Dictionary<string, object> Str(int max = 300) => O("type", "string", "maxLength", (double)max);
        private static Dictionary<string, object> En(IEnumerable<string> v) => O("type", "string", "enum", L(v.Distinct()));

        private static Dictionary<string, object> Obj(Dictionary<string, object> props, params string[] required) =>
            O("type", "object", "properties", props, "required", L(required), "additionalProperties", false);

        /// <summary>
        /// 구조화 출력에서 1단계 TC 수 상한. 작은 모델은 근거가 같은 거의 똑같은 TC 를 여럿 만들고,
        /// TC 마다 2단계 호출이 붙어 실패 지점만 늘어서 검증기 상한(8)보다 낮게 둔다.
        /// </summary>
        public const int Stage1MaxCases = 5;

        public static string Stage1(string requirementId, EvidenceList evidence)
        {
            var ev = evidence != null
                ? Obj(O("ref", En(evidence.RefNames())), "ref")
                : Obj(O("quote", Str()), "quote");

            var tc = Obj(O(
                    "title", Str(),
                    "technique", En(TcDesignValidator.Techniques),
                    "priority", En(TcDesignValidator.Priorities),
                    "evidence", ev,
                    "precondition", Str(),
                    "steps", O("type", "array", "items", Str(200), "minItems", 1.0, "maxItems", 8.0),
                    "testData", Str(),
                    "expected", Str()),
                "title", "technique", "priority", "evidence", "precondition", "steps", "testData", "expected");

            var root = Obj(O(
                    "requirementId", En(new[] { requirementId }),
                    "testCases", O("type", "array", "items", tc, "minItems", 1.0, "maxItems", (double)Stage1MaxCases)),
                "requirementId", "testCases");
            return Json.ReSerialize(root);
        }

        /// <summary>요구사항 한 건의 실행 계획 전체 스키마.</summary>
        public static string Stage2(string requirementId, int designCount, ApiCatalog catalog, IList<string> classes, bool autoEvidence)
        {
            var idx = Enumerable.Range(0, Math.Max(designCount, 1)).Select(i => (object)(double)i).ToList();
            var root = Obj(O(
                    "requirementId", En(new[] { requirementId }),
                    "cases", O("type", "array", "items", Case(catalog, classes, autoEvidence, idx), "minItems", 0.0, "maxItems", (double)Math.Max(designCount, 1)),
                    "unconvertible", O("type", "array", "items", Obj(O("designIndex", O("enum", idx), "reason", Str()), "designIndex", "reason"))),
                "requirementId", "cases");
            return Json.ReSerialize(root);
        }

        /// <summary>TC 하나의 변환 스키마: {"case": {...}} 또는 {"unconvertible": "사유"}.</summary>
        /// <summary>
        /// TC 하나의 변환 스키마: {"case": {...}} 또는 {"unconvertible": "사유"}.
        /// allowUnconvertible 이 false 면 case 만 허용한다(재시도에서 오류를 고치는 대신 변환 불가로 도망가는 것을 막는다).
        /// </summary>
        public static string Stage2Case(ApiCatalog catalog, IList<string> classes, bool autoEvidence, int designIndex, bool reasoning = false,
            bool allowUnconvertible = true)
        {
            var idx = new List<object> { (double)designIndex };
            var caseSchema = Case(catalog, classes, autoEvidence, idx);
            var branches = new List<object>
            {
                reasoning ? Obj(O("reasoning", Str(700), "case", caseSchema), "reasoning", "case") : Obj(O("case", caseSchema), "case"),
            };
            if (allowUnconvertible)
                branches.Add(reasoning ? Obj(O("reasoning", Str(700), "unconvertible", Str(300)), "reasoning", "unconvertible") : Obj(O("unconvertible", Str()), "unconvertible"));
            var root = branches.Count == 1 ? (Dictionary<string, object>)branches[0] : O("anyOf", branches);
            return Json.ReSerialize(root);
        }

        private static Dictionary<string, object> Case(ApiCatalog catalog, IList<string> classes, bool autoEvidence, List<object> designIndexes)
        {
            var steps = Steps(catalog, classes, autoEvidence);
            return Obj(O(
                    "name", O("type", "string", "pattern", "^[A-Za-z][A-Za-z0-9_]{2,80}$", "maxLength", 81.0),
                    "pattern", En(ExecPlanValidator.Patterns),
                    "designIndex", O("enum", designIndexes),
                    "steps", O("type", "array", "items", steps, "minItems", 2.0, "maxItems", 30.0)),
                "name", "pattern", "designIndex", "steps");
        }

        private static Dictionary<string, object> Steps(ApiCatalog catalog, IList<string> classes, bool autoEvidence)
        {
            var creatable = new List<string>();
            var publicMethods = new List<string>();
            var publicStatic = new List<string>();
            var privateMethods = new List<string>();
            var privateStatic = new List<string>();
            var readable = new List<string>();
            var inject = new List<string>();
            var staticTypes = new List<string>();

            foreach (var name in classes)
            {
                var cls = catalog.Get(name);
                if (cls == null) continue;
                if (cls.IsCreatable) creatable.Add(cls.Name);
                foreach (var c in catalog.Chain(name))
                {
                    foreach (var m in c.Members)
                    {
                        if (m.MemberKind == "method")
                        {
                            var target = m.IsPublic ? (m.IsStatic ? publicStatic : publicMethods) : (m.IsStatic ? privateStatic : privateMethods);
                            target.AddRange(m.Names);
                            if (m.IsStatic) staticTypes.Add(name);
                        }
                        else if (m.IsPublic) readable.AddRange(m.Names);
                    }
                    foreach (var f in c.Inject) inject.AddRange(f.Names);
                }
            }

            var varName = O("type", "string", "pattern", "^[a-z][A-Za-z0-9]{0,30}$", "maxLength", 31.0);
            var value = Value(catalog);
            var variants = new List<object>();

            // 만들 수 있는 클래스마다 따로 둔다. fields 에는 그 클래스의 공개 필드·프로퍼티만, on 은 컴포넌트에만 허용한다.
            foreach (var name in creatable.Distinct())
            {
                var cls = catalog.Get(name);
                var settable = catalog.Chain(name).SelectMany(c => c.Members)
                    .Where(m => m.IsPublic && (m.MemberKind == "field" || (m.MemberKind == "property" && IsSettable(m.Signature))))
                    .SelectMany(m => m.Names).Distinct().ToList();
                var props = O("op", En(new[] { "create" }), "as", varName, "type", En(new[] { name }));
                if (cls.Kind == "component") props["on"] = varName;
                if (settable.Count > 0)
                {
                    var fp = new Dictionary<string, object>();
                    foreach (var f in settable) fp[f] = value;
                    props["fields"] = O("type", "object", "properties", fp, "additionalProperties", false);
                }
                variants.Add(Obj(props, "op", "as", "type"));
            }
            variants.Add(Obj(O("op", En(new[] { "awake" }), "target", varName), "op", "target"));
            if (inject.Count > 0)
                variants.Add(Obj(O("op", En(new[] { "setField" }), "target", varName, "field", En(inject), "value", value), "op", "target", "field", "value"));

            var args = O("type", "array", "items", value, "maxItems", 6.0);
            if (publicMethods.Count > 0)
                variants.Add(Obj(O("op", En(new[] { "call" }), "target", varName, "method", En(publicMethods), "args", args, "as", varName), "op", "target", "method"));
            if (publicStatic.Count > 0)
                variants.Add(Obj(O("op", En(new[] { "call" }), "static", O("type", "boolean", "enum", new List<object> { true }), "type", En(staticTypes),
                    "method", En(publicStatic), "args", args, "as", varName), "op", "static", "type", "method"));
            if (privateMethods.Count > 0)
                variants.Add(Obj(O("op", En(new[] { "invokePrivate" }), "target", varName, "method", En(privateMethods), "args", args, "as", varName), "op", "target", "method"));
            if (privateStatic.Count > 0)
                variants.Add(Obj(O("op", En(new[] { "invokePrivate" }), "static", O("type", "boolean", "enum", new List<object> { true }), "type", En(staticTypes),
                    "method", En(privateStatic), "args", args, "as", varName), "op", "static", "type", "method"));

            variants.Add(Obj(O("op", En(new[] { "measureDt" }), "as", varName), "op", "as"));
            variants.Add(Obj(O("op", En(new[] { "expectLog" }), "pattern", Str(), "level", En(new[] { "Error", "Warning", "Log" })), "op", "pattern"));

            var actual = readable.Count > 0
                ? Obj(O("target", varName, "member", En(readable)), "target")
                : Obj(O("target", varName), "target");

            var noValue = new[] { "true", "false", "null", "notNull" };
            var withValue = new[] { "equal", "notEqual", "greater", "less", "greaterOrEqual", "lessOrEqual" };

            foreach (var op in new[] { "assume", "expect" })
            {
                var tail = op == "assume" ? new[] { "why" } : (autoEvidence ? new string[0] : new[] { "evidence" });
                Dictionary<string, object> P(params object[] kv)
                {
                    var p = O(kv);
                    foreach (var t in tail) p[t] = Str();
                    return p;
                }
                string[] R(params string[] r) => r.Concat(op == "expect" && !autoEvidence ? new[] { "evidence" } : new string[0]).ToArray();

                variants.Add(Obj(P("op", En(new[] { op }), "actual", actual, "is", En(noValue)), R("op", "actual", "is")));
                variants.Add(Obj(P("op", En(new[] { op }), "actual", actual, "is", En(withValue), "expected", value), R("op", "actual", "is", "expected")));
                variants.Add(Obj(P("op", En(new[] { op }), "actual", actual, "is", En(new[] { "approx" }), "expected", value, "tolerance", O("type", "number")),
                    R("op", "actual", "is", "expected", "tolerance")));
                if (op == "expect")
                    variants.Add(Obj(P("op", En(new[] { op }), "actual", actual, "is", En(new[] { "equal", "approx" }),
                            "expectedMinus", Obj(O("value", value, "dt", varName), "value", "dt"), "tolerance", O("type", "number")),
                        R("op", "actual", "is", "expectedMinus")));
            }

            return O("anyOf", variants);
        }

        private static bool IsSettable(string signature)
        {
            var sig = signature ?? "";
            return sig.Contains("set") && !sig.Contains("private set") && !sig.Contains("internal set") && !sig.Contains("protected set");
        }

        private static Dictionary<string, object> Value(ApiCatalog catalog)
        {
            var variants = new List<object>
            {
                O("type", "number"),
                O("type", "string", "maxLength", 120.0),
                O("type", "boolean"),
                Obj(O("ref", O("type", "string", "pattern", "^[a-z][A-Za-z0-9]{0,30}$", "maxLength", 31.0), "member", Str()), "ref"),
                Obj(O("vec3", O("type", "array", "items", O("type", "number"), "minItems", 3.0, "maxItems", 3.0)), "vec3"),
            };

            var enumTypes = catalog.EnumTypeNames.ToList();
            if (enumTypes.Count > 0)
            {
                var names = enumTypes.SelectMany(t => catalog.EnumValues(t) ?? (IReadOnlyCollection<string>)new string[0]).Distinct().ToList();
                variants.Add(Obj(O("enum", En(enumTypes), "name", names.Count > 0 ? En(names) : Str()), "enum", "name"));
            }
            return O("anyOf", variants);
        }
    }
}
