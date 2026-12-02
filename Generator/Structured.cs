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
        /// 값 자리에 변수 이름을 문자열로 쓴 경우({"args": ["ingredientDefinition"]}) 앞에서 만든 객체 변수를 가리키는 {"ref": 이름} 으로 바꾼다.
        /// 객체 변수 이름과 글자까지 같은 문자열만 바꾼다. 그대로 두면 문자열 상수로 렌더링돼 컴파일 오류가 난다.
        /// </summary>
        public static void FixVariableStrings(object parsed)
        {
            var root = parsed as Dictionary<string, object>;
            if (root == null || !(root.TryGetValue("cases", out var cs) && cs is List<object> cases)) return;
            foreach (var c in cases.OfType<Dictionary<string, object>>())
            {
                if (!(c.TryGetValue("steps", out var st) && st is List<object> steps)) continue;
                var objects = new HashSet<string>();
                foreach (var step in steps.OfType<Dictionary<string, object>>())
                {
                    if (step.TryGetValue("args", out var a) && a is List<object> args)
                        for (var i = 0; i < args.Count; i++) args[i] = AsRef(args[i], objects);
                    if (step.ContainsKey("value")) step["value"] = AsRef(step["value"], objects);
                    if (step.ContainsKey("expected")) step["expected"] = AsRef(step["expected"], objects);
                    if (step.TryGetValue("fields", out var f) && f is Dictionary<string, object> fields)
                        foreach (var k in fields.Keys.ToList()) fields[k] = AsRef(fields[k], objects);

                    if ((step.TryGetValue("op", out var op) && (op as string) == "create") && step.TryGetValue("as", out var name) && name is string n)
                        objects.Add(n);
                }
            }
        }

        /// <summary>
        /// 호출 결과 변수(result, result2 …)를 같은 이름으로 다시 정의하면, 다시 정의한 쪽을 비어 있는 다음 번호로 바꾸고
        /// 그 뒤의 참조를 새 이름으로 고친다. 뒤의 참조는 가장 최근 결과를 뜻하므로 의미는 그대로다.
        /// </summary>
        public static void RenameShadowedResults(object parsed)
        {
            var root = parsed as Dictionary<string, object>;
            if (root == null || !(root.TryGetValue("cases", out var cs) && cs is List<object> cases)) return;
            foreach (var c in cases.OfType<Dictionary<string, object>>())
            {
                if (!(c.TryGetValue("steps", out var st) && st is List<object> steps)) continue;
                var used = new HashSet<string>();
                var current = new Dictionary<string, string>();       // 원래 이름 → 지금 가리키는 이름
                foreach (var step in steps.OfType<Dictionary<string, object>>())
                {
                    RewriteRefs(step, current);
                    if (step.TryGetValue("as", out var a) && a is string name)
                    {
                        if (used.Contains(name) && Regex.IsMatch(name, "^result[0-9]*$"))
                        {
                            var n = 2;
                            while (used.Contains("result" + n)) n++;
                            var fresh = "result" + n;
                            step["as"] = fresh;
                            current[name] = fresh;
                            used.Add(fresh);
                        }
                        else used.Add(name);
                    }
                }
            }
        }

        private static void RewriteRefs(object node, Dictionary<string, string> current)
        {
            if (current.Count == 0) return;
            if (node is Dictionary<string, object> d)
            {
                foreach (var k in d.Keys.ToList())
                {
                    if ((k == "ref" || k == "target" || k == "dt") && d[k] is string s && current.TryGetValue(s, out var now)) d[k] = now;
                    else if (k != "as") RewriteRefs(d[k], current);
                }
            }
            else if (node is List<object> l) foreach (var x in l) RewriteRefs(x, current);
        }

        /// <summary>
        /// pattern 은 보고용 표시다. 적은 패턴에 필요한 단계가 없으면 실제 단계에 맞는 패턴으로 바꾼다
        /// (expectLog → P7, measureDt → P4, invokePrivate → P3, setField → P2, call → P1).
        /// </summary>
        public static void FixPatterns(object parsed)
        {
            var root = parsed as Dictionary<string, object>;
            if (root == null || !(root.TryGetValue("cases", out var cs) && cs is List<object> cases)) return;
            var needs = new Dictionary<string, string> { { "P1", "call" }, { "P2", "setField" }, { "P3", "invokePrivate" }, { "P4", "measureDt" }, { "P7", "expectLog" } };
            foreach (var c in cases.OfType<Dictionary<string, object>>())
            {
                if (!(c.TryGetValue("steps", out var st) && st is List<object> steps)) continue;
                var ops = new HashSet<string>(steps.OfType<Dictionary<string, object>>().Select(x => x.TryGetValue("op", out var o) ? o as string : null).Where(x => x != null));
                var pattern = c.TryGetValue("pattern", out var pv) ? pv as string : null;
                if (pattern != null && needs.TryGetValue(pattern, out var need) && !ops.Contains(need))
                {
                    foreach (var pick in new[] { "P7", "P4", "P3", "P2", "P1" })
                        if (ops.Contains(needs[pick])) { c["pattern"] = pick; break; }
                }
            }
        }

        /// <summary>
        /// void 메서드 호출에 붙은 as(결과 변수)를 뗀다. 그 변수를 뒤에서 쓰지 않을 때만 뗀다(쓰면 검증기가 알린다).
        /// 그대로 두면 'var result = void 호출' 이 되어 컴파일되지 않는다.
        /// </summary>
        private static CatalogMember CalledMember(Dictionary<string, object> step, Dictionary<string, string> types, ApiCatalog catalog)
        {
            string cls = null;
            if (step.TryGetValue("static", out var sv) && sv is bool sb && sb) cls = step.TryGetValue("type", out var st2) ? st2 as string : null;
            else if (step.TryGetValue("target", out var tg) && tg is string tgs) types.TryGetValue(tgs, out cls);
            var method = step.TryGetValue("method", out var mv) ? mv as string : null;
            return cls != null && method != null ? catalog.FindMember(cls, method) : null;
        }

        private static bool ReturnsVoid(CatalogMember m)
        {
            var head = m.Signature.Split('(')[0].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return head.Length >= 2 && head[head.Length - 2] == "void";
        }

        /// <summary>
        /// 결과를 받지 않은 호출(as 없음) 뒤에서 정의되지 않은 result, result2 같은 이름을 쓰면, 바로 앞의 값을 돌려주는 호출이 그 이름으로 결과를 받게 한다.
        /// 매개변수가 없는 메서드에 인자를 주면(예: Update(dt)) 인자를 지운다.
        /// v64: 오늘 실행한 생성들의 재시도 사유 중 "정의되지 않은 변수다: result2"(68회)와 "Update 의 매개변수는 0개다"(50회)가 두 번째, 세 번째로 많았다.
        /// </summary>
        public static void BindResultsAndDropExtraArgs(object parsed, ApiCatalog catalog)
        {
            var root = parsed as Dictionary<string, object>;
            if (root == null || catalog == null || !(root.TryGetValue("cases", out var cs) && cs is List<object> cases)) return;
            foreach (var c in cases.OfType<Dictionary<string, object>>())
            {
                if (!(c.TryGetValue("steps", out var st) && st is List<object> steps)) continue;
                var types = new Dictionary<string, string>();
                var defined = new HashSet<string>();
                var list = steps.OfType<Dictionary<string, object>>().ToList();
                for (var i = 0; i < list.Count; i++)
                {
                    var step = list[i];
                    var op = step.TryGetValue("op", out var o) ? o as string : null;
                    if (op == "call" || op == "invokePrivate")
                    {
                        var m = CalledMember(step, types, catalog);
                        if (m?.Signature != null && m.Signature.Contains("()") && step.TryGetValue("args", out var av) && av is List<object> al && al.Count > 0)
                            step["args"] = new List<object>();
                    }
                    var used = new List<string>();
                    CollectNames(step, used, top: true);
                    foreach (var name in used.Distinct())
                    {
                        if (defined.Contains(name) || !System.Text.RegularExpressions.Regex.IsMatch(name, "^result[0-9]*$")) continue;
                        for (var j = i - 1; j >= 0; j--)
                        {
                            var p = list[j];
                            var pop = p.TryGetValue("op", out var po) ? po as string : null;
                            if (pop != "call" && pop != "invokePrivate") continue;
                            if (p.ContainsKey("as")) break;
                            var pm = CalledMember(p, types, catalog);
                            if (pm?.Signature == null || ReturnsVoid(pm)) continue;
                            p["as"] = name;
                            defined.Add(name);
                            break;
                        }
                    }
                    if (step.TryGetValue("as", out var a) && a is string an)
                    {
                        defined.Add(an);
                        if (op == "create" && step.TryGetValue("type", out var t) && t is string tn) types[an] = tn;
                    }
                }
            }
        }

        /// <summary>
        /// 객체가 와야 할 자리(메서드 인자, 주입 필드)에 열거형 값을 넣었으면, 그 자리 형식(또는 만들 수 있는 하위 형식) 객체를 만들어 넣는다.
        /// 같은 열거형 멤버를 가진 하위 형식을 먼저 고른다(IngredientType 이면 Type 멤버가 있는 IngredientItem). 이미 그 형식 변수가 있으면 그것을 쓴다.
        /// v66: v64 21건 재시도 사유에서 "IngredientType 열거형 값을 넣을 수 없다"(IngredientItem 인자, Carryable 필드)가 32회로 가장 많았고,
        /// 오류 문구로 넣을 변수를 알려 준 v63 은 효과가 없었다. 모델은 재료를 객체가 아니라 종류 값으로 생각한다.
        /// </summary>
        public static List<string> EnumArgsToObjects(object parsed, ApiCatalog catalog)
        {
            var made = new List<string>();
            var root = parsed as Dictionary<string, object>;
            if (root == null || catalog == null || !(root.TryGetValue("cases", out var cs) && cs is List<object> cases)) return made;
            foreach (var c in cases.OfType<Dictionary<string, object>>())
            {
                if (!(c.TryGetValue("steps", out var st) && st is List<object> steps)) continue;
                var types = new Dictionary<string, string>();
                for (var i = 0; i < steps.Count; i++)
                {
                    var step = steps[i] as Dictionary<string, object>;
                    if (step == null) continue;
                    var op = step.TryGetValue("op", out var o) ? o as string : null;
                    var slots = new List<KeyValuePair<string, Action<object>>>();   // (자리 형식, 값 바꾸기)
                    if (op == "call" || op == "invokePrivate")
                    {
                        var m = CalledMember(step, types, catalog);
                        if (m?.Signature != null && step.TryGetValue("args", out var av) && av is List<object> args)
                        {
                            var inner = m.Signature.Contains("(") ? m.Signature.Substring(m.Signature.IndexOf('(') + 1).TrimEnd(')', ' ') : "";
                            var pars = inner.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim().Split('=')[0].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)).ToList();
                            for (var k = 0; k < args.Count && k < pars.Count; k++)
                            {
                                if (pars[k].Length < 2) continue;
                                var idx = k;
                                slots.Add(new KeyValuePair<string, Action<object>>(pars[k][0] + "|" + Json.ReSerialize(args[k]), v => args[idx] = v));
                            }
                        }
                    }
                    else if (op == "setField" && step.TryGetValue("target", out var tg) && tg is string tgs && types.TryGetValue(tgs, out var tcls)
                             && step.TryGetValue("field", out var fv) && fv is string fs && step.TryGetValue("value", out var val))
                    {
                        var f = catalog.FindInjectField(tcls, fs);
                        if (f?.Type != null) slots.Add(new KeyValuePair<string, Action<object>>(f.Type + "|" + Json.ReSerialize(val), v => step["value"] = v));
                    }
                    foreach (var slot in slots)
                    {
                        var bar = slot.Key.IndexOf('|');
                        var need = slot.Key.Substring(0, bar).Trim();
                        if (!catalog.Has(need)) continue;
                        var value = Json.Parse(slot.Key.Substring(bar + 1)) as Dictionary<string, object>;
                        if (value == null) continue;
                        string enumType = null;
                        if (value.TryGetValue("enum", out var en) && en is string ens) enumType = ens;
                        // 다른 형식의 객체 변수를 넣은 경우(ThrownItem 을 Carryable 자리에)도 같은 방법으로 바꾼다
                        else if (!(value.TryGetValue("ref", out var rv) && rv is string rvs && !value.ContainsKey("member")
                                   && types.TryGetValue(rvs, out var rcls) && !catalog.IsKindOf(rcls, need))) continue;
                        var kinds = catalog.Classes.Where(k => k.IsCreatable && catalog.IsKindOf(k.Name, need)).ToList();
                        if (kinds.Count == 0) continue;
                        var pick = (enumType == null ? null : kinds.FirstOrDefault(k => k.Members.Any(mm => (mm.Signature ?? "").Split(new[] { ' ', '{' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() == enumType))) ?? kinds[0];
                        var existing = types.FirstOrDefault(kv => kv.Value == pick.Name).Key;
                        if (existing == null)
                        {
                            var name = VarBase(pick.Name);
                            var n = 2;
                            while (types.ContainsKey(name)) name = VarBase(pick.Name) + n++;
                            steps.Insert(i, new Dictionary<string, object> { { "op", "create" }, { "as", name }, { "type", pick.Name } });
                            types[name] = pick.Name;
                            existing = name;
                            made.Add(pick.Name);
                            // 초기화 호출(EnsureInitCalls)이 필요한 인자 형식도 만들 수 있게 알린다(IngredientItem.Initialize(IngredientDefinition))
                            foreach (var init in catalog.InitMethodsOf(pick.Name))
                                foreach (var pt in RequiredParamTypes(catalog.FindMember(pick.Name, init)?.Signature) ?? new List<string>())
                                    made.Add(pt);
                            i++;
                        }
                        slot.Value(new Dictionary<string, object> { { "ref", existing } });
                    }
                    if (op == "create" && step.TryGetValue("as", out var a) && a is string an && step.TryGetValue("type", out var t) && t is string tn) types[an] = tn;
                }
            }
            return made;
        }

        private static string VarBase(string className) => Schemas.VarBase(className);

        public static void DropVoidResults(object parsed, ApiCatalog catalog)
        {
            var root = parsed as Dictionary<string, object>;
            if (root == null || catalog == null || !(root.TryGetValue("cases", out var cs) && cs is List<object> cases)) return;
            foreach (var c in cases.OfType<Dictionary<string, object>>())
            {
                if (!(c.TryGetValue("steps", out var st) && st is List<object> steps)) continue;
                var types = new Dictionary<string, string>();
                var list = steps.OfType<Dictionary<string, object>>().ToList();
                for (var i = 0; i < list.Count; i++)
                {
                    var step = list[i];
                    var op = step.TryGetValue("op", out var o) ? o as string : null;
                    if (op == "create" && step.TryGetValue("as", out var a) && a is string an && step.TryGetValue("type", out var t) && t is string tn) types[an] = tn;
                    if ((op != "call" && op != "invokePrivate") || !(step.TryGetValue("as", out var rv) && rv is string resultName)) continue;

                    string cls = null;
                    if (step.TryGetValue("static", out var sv) && sv is bool sb && sb) cls = step.TryGetValue("type", out var st2) ? st2 as string : null;
                    else if (step.TryGetValue("target", out var tg) && tg is string tgs) types.TryGetValue(tgs, out cls);
                    var method = step.TryGetValue("method", out var mv) ? mv as string : null;
                    var m = cls != null && method != null ? catalog.FindMember(cls, method) : null;
                    if (m == null || m.Signature == null) continue;
                    var head = m.Signature.Split('(')[0].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (head.Length < 2 || head[head.Length - 2] != "void") continue;

                    var usedLater = list.Skip(i + 1).Any(x => Json.ReSerialize(x).Contains("\"" + resultName + "\""));
                    if (!usedLater) step.Remove("as");
                }
            }
        }

        /// <summary>
        /// 결과를 받지 않은 Try 메서드(bool 을 돌려주는 준비 호출, 예: TryPlace)는 결과를 받아 assume 으로 성공을 확인한다.
        /// 준비가 실패하면 엉뚱한 기대값 실패 대신 '준비 오류'와 그 호출 이름이 남아, 실행 결과로 고칠 때 원인을 알 수 있다.
        /// 첫 expect 보다 앞에 있는 호출만, case 당 assume 4개까지 넣는다.
        /// </summary>
        public static void AssumeTryCalls(object parsed, ApiCatalog catalog)
        {
            var root = parsed as Dictionary<string, object>;
            if (root == null || catalog == null || !(root.TryGetValue("cases", out var cs) && cs is List<object> cases)) return;
            foreach (var c in cases.OfType<Dictionary<string, object>>())
            {
                if (!(c.TryGetValue("steps", out var st) && st is List<object> steps)) continue;
                var types = new Dictionary<string, string>();
                var assumes = steps.OfType<Dictionary<string, object>>().Count(x => (x.TryGetValue("op", out var o0) ? o0 as string : null) == "assume");
                var text = Json.ReSerialize(steps);
                for (var i = 0; i < steps.Count && assumes < 4; i++)
                {
                    var step = steps[i] as Dictionary<string, object>;
                    if (step == null) continue;
                    var op = step.TryGetValue("op", out var o) ? o as string : null;
                    if (op == "expect") break;
                    if (op == "create" && step.TryGetValue("as", out var a) && a is string an && step.TryGetValue("type", out var t) && t is string tn) types[an] = tn;
                    if (op != "call" || step.ContainsKey("as") || !(step.TryGetValue("target", out var tg) && tg is string target)) continue;
                    var method = step.TryGetValue("method", out var mv) ? mv as string : null;
                    if (method == null || !method.StartsWith("Try") || !types.TryGetValue(target, out var cls)) continue;
                    var m = catalog.FindMember(cls, method);
                    if (m == null || m.Signature == null) continue;
                    var head = m.Signature.Split('(')[0].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (head.Length < 2 || head[head.Length - 2] != "bool") continue;

                    string name = null;
                    foreach (var cand in new[] { "result", "result2", "result3", "result4", "result5" })
                        if (!text.Contains("\"" + cand + "\"")) { name = cand; break; }
                    if (name == null) continue;
                    text += "\"" + name + "\"";
                    step["as"] = name;
                    var args = step.TryGetValue("args", out var av) && av is List<object> al ? string.Join(", ", al.Select(x => x is Dictionary<string, object> d && d.TryGetValue("ref", out var r) ? r as string : Json.ReSerialize(x))) : "";
                    steps.Insert(i + 1, new Dictionary<string, object>
                    {
                        { "op", "assume" }, { "actual", new Dictionary<string, object> { { "target", name } } }, { "is", "true" },
                        { "why", target + "." + method + "(" + args + ") 가 성공해야 다음 단계를 시험할 수 있다" }
                    });
                    assumes++;
                    i++;
                }
            }
        }

        /// <summary>
        /// 만들지 않은 객체 변수를 쓰면, 변수 이름 규칙(ingredientItem → IngredientItem)으로 클래스를 알아내 처음 쓰는 단계 앞에 create 를 넣는다.
        /// 이번 요구사항의 만들 수 있는 클래스에 해당할 때만 넣는다. 수명주기나 짝 컴포넌트 같은 준비 규칙은 그대로 검증기가 본다.
        /// </summary>
        public static void DeclareMissingObjects(object parsed, ApiCatalog catalog, IEnumerable<string> classes)
        {
            var root = parsed as Dictionary<string, object>;
            if (root == null || catalog == null || !(root.TryGetValue("cases", out var cs) && cs is List<object> cases)) return;
            var byVar = new Dictionary<string, string>();
            foreach (var c in classes)
            {
                var cls = catalog.Get(c);
                if (cls == null || !cls.IsCreatable) continue;
                var b = Schemas.VarBase(cls.Name);
                byVar[b] = cls.Name; byVar[b + "2"] = cls.Name; byVar[b + "3"] = cls.Name;
            }

            foreach (var c in cases.OfType<Dictionary<string, object>>())
            {
                if (!(c.TryGetValue("steps", out var st) && st is List<object> steps)) continue;
                var defined = new HashSet<string>();
                var definedTypes = new List<string>();
                for (var i = 0; i < steps.Count; i++)
                {
                    var step = steps[i] as Dictionary<string, object>;
                    if (step == null) continue;
                    var used = new List<string>();
                    CollectNames(step, used, top: true);
                    foreach (var name in used.Distinct())
                    {
                        if (defined.Contains(name) || !byVar.TryGetValue(name, out var type)) continue;
                        // 이미 만든 객체가 RequireComponent 로 자동으로 붙이는 클래스라면 그 자동 부착 컴포넌트를 뜻한 것이다.
                        // 검증기 안내대로, 그 컴포넌트를 먼저 만들고 본체를 그 변수에 on 으로 붙이게 바꾼다(본체에 on 이 없을 때만).
                        var hostIndex = -1;
                        for (var h = 0; h < i; h++)
                        {
                            var hs = steps[h] as Dictionary<string, object>;
                            if (hs == null || (hs.TryGetValue("op", out var hop) ? hop as string : null) != "create") continue;
                            var ht = hs.TryGetValue("type", out var htv) ? htv as string : null;
                            if (ht != null && catalog.Get(ht)?.Requires.Contains(type) == true && !hs.ContainsKey("on")) { hostIndex = h; break; }
                        }
                        if (hostIndex >= 0)
                        {
                            ((Dictionary<string, object>)steps[hostIndex])["on"] = name;
                            steps.Insert(hostIndex, new Dictionary<string, object> { { "op", "create" }, { "as", name }, { "type", type } });
                            defined.Add(name);
                            definedTypes.Add(type);
                            i++;
                            continue;
                        }
                        if (definedTypes.Any(t => catalog.Get(t)?.Requires.Contains(type) == true)) continue;
                        steps.Insert(i, new Dictionary<string, object> { { "op", "create" }, { "as", name }, { "type", type } });
                        defined.Add(name);
                        definedTypes.Add(type);
                        i++;
                    }
                    if (step.TryGetValue("as", out var a) && a is string an)
                    {
                        defined.Add(an);
                        if (step.TryGetValue("type", out var ty) && ty is string tys && (step.TryGetValue("op", out var op) && (op as string) == "create")) definedTypes.Add(tys);
                    }
                }
            }
        }

        /// <summary>
        /// 같은 변수를 같은 형식으로 두 번 만든 create 는 뒤의 것을 지우고, 뒤에만 있던 fields 는 앞의 create 에 합친다.
        /// v62: 평가용 15건(e1)에서 2단계 실패 6건 중 4건이 "같은 이름의 변수가 이미 있다"였다. 모델이 변수를 만들기 전에
        /// on 이나 target 으로 먼저 쓰면 DeclareMissingObjects 가 create 를 앞에 넣는데, 모델이 원래 쓴 create 가 뒤에 남아 겹쳤다.
        /// 형식이 다르면 다른 객체를 뜻한 것이므로 건드리지 않는다(검증기가 알린다).
        /// </summary>
        public static void DropDuplicateCreates(object parsed)
        {
            var root = parsed as Dictionary<string, object>;
            if (root == null || !(root.TryGetValue("cases", out var cs) && cs is List<object> cases)) return;
            foreach (var c in cases.OfType<Dictionary<string, object>>())
            {
                if (!(c.TryGetValue("steps", out var st) && st is List<object> steps)) continue;
                var first = new Dictionary<string, Dictionary<string, object>>();
                for (var i = 0; i < steps.Count; i++)
                {
                    var step = steps[i] as Dictionary<string, object>;
                    if (step == null || (step.TryGetValue("op", out var op) ? op as string : null) != "create") continue;
                    if (!(step.TryGetValue("as", out var a) && a is string name)) continue;
                    if (!first.TryGetValue(name, out var earlier)) { first[name] = step; continue; }
                    var t1 = earlier.TryGetValue("type", out var x1) ? x1 as string : null;
                    var t2 = step.TryGetValue("type", out var x2) ? x2 as string : null;
                    if (t1 == null || t1 != t2) continue;
                    if (step.TryGetValue("fields", out var f2) && f2 is Dictionary<string, object> later)
                    {
                        if (!(earlier.TryGetValue("fields", out var f1) && f1 is Dictionary<string, object> ef)) earlier["fields"] = ef = new Dictionary<string, object>();
                        foreach (var kv in later) if (!ef.ContainsKey(kv.Key)) ef[kv.Key] = kv.Value;
                    }
                    steps.RemoveAt(i);
                    i--;
                }
            }
        }

        private static void CollectNames(object node, List<string> into, bool top)
        {
            if (node is Dictionary<string, object> d)
            {
                foreach (var kv in d)
                {
                    if ((kv.Key == "ref" || kv.Key == "on" || (kv.Key == "target")) && kv.Value is string s) into.Add(s);
                    else if (kv.Key == "args" && kv.Value is List<object> al) { foreach (var x in al) if (x is string xs) into.Add(xs); else CollectNames(x, into, false); }
                    else if (kv.Key != "as") CollectNames(kv.Value, into, false);
                }
            }
            else if (node is List<object> l) foreach (var x in l) CollectNames(x, into, false);
        }

        /// <summary>
        /// 카탈로그 생성 방법이 요구하는 초기화 호출(예: IngredientItem 은 Initialize(정의))이 빠졌으면 create 바로 뒤에 넣는다.
        /// 필수 인자가 모두 이번 요구사항의 만들 수 있는 클래스일 때만 넣는다(그 객체가 없으면 함께 만든다). 숫자 같은 인자가 필요하면 넣지 않고 검증기에 맡긴다.
        /// </summary>
        public static void EnsureInitCalls(object parsed, ApiCatalog catalog, IEnumerable<string> classes)
        {
            var root = parsed as Dictionary<string, object>;
            if (root == null || catalog == null || !(root.TryGetValue("cases", out var cs) && cs is List<object> cases)) return;
            var creatable = new HashSet<string>(classes.Where(c => catalog.Get(c)?.IsCreatable == true));

            foreach (var c in cases.OfType<Dictionary<string, object>>())
            {
                if (!(c.TryGetValue("steps", out var st) && st is List<object> steps)) continue;
                for (var i = 0; i < steps.Count; i++)
                {
                    var step = steps[i] as Dictionary<string, object>;
                    if (step == null || (step.TryGetValue("op", out var op) ? op as string : null) != "create") continue;
                    var name = step.TryGetValue("as", out var a) ? a as string : null;
                    var type = step.TryGetValue("type", out var t) ? t as string : null;
                    if (name == null || type == null) continue;

                    foreach (var init in catalog.InitMethodsOf(type))
                    {
                        var member = catalog.FindMember(type, init);
                        var pars = RequiredParamTypes(member?.Signature);
                        if (pars == null || pars.Any(p => !creatable.Contains(p))) continue;

                        var existingCall = steps.Skip(i + 1).OfType<Dictionary<string, object>>().FirstOrDefault(x =>
                            (x.TryGetValue("target", out var tg) ? tg as string : null) == name && (x.TryGetValue("method", out var mm) ? mm as string : null) == init);
                        if (existingCall != null)
                        {
                            // 모델이 부르긴 했지만 필수 인자가 그 형식의 객체 변수가 아니면 인자만 바로잡는다.
                            var callArgs = existingCall.TryGetValue("args", out var ca) ? ca as List<object> : null;
                            var okArgs = callArgs != null && callArgs.Count >= pars.Count && pars.Select((p, k) =>
                                callArgs[k] is Dictionary<string, object> rd && !rd.ContainsKey("member") && rd.TryGetValue("ref", out var rn) && rn is string rns
                                && steps.OfType<Dictionary<string, object>>().Any(x => (x.TryGetValue("as", out var xa) ? xa as string : null) == rns
                                    && (x.TryGetValue("type", out var xt) ? xt as string : null) == p)).All(b => b);
                            if (okArgs) continue;
                            var fixedArgs = new List<object>();
                            foreach (var p in pars)
                            {
                                var ex = steps.OfType<Dictionary<string, object>>().FirstOrDefault(x =>
                                    (x.TryGetValue("op", out var o2) ? o2 as string : null) == "create" && (x.TryGetValue("type", out var t2) ? t2 as string : null) == p);
                                var an2 = ex != null ? ex["as"] as string : Schemas.VarBase(p);
                                if (ex == null) { steps.Insert(i, new Dictionary<string, object> { { "op", "create" }, { "as", an2 }, { "type", p } }); i++; }
                                fixedArgs.Add(new Dictionary<string, object> { { "ref", an2 } });
                            }
                            existingCall["args"] = fixedArgs;
                            continue;
                        }

                        var args = new List<object>();
                        var insertAt = i + 1;
                        foreach (var p in pars)
                        {
                            var existing = steps.Take(i).OfType<Dictionary<string, object>>().FirstOrDefault(x =>
                                (x.TryGetValue("op", out var o2) ? o2 as string : null) == "create" && (x.TryGetValue("type", out var t2) ? t2 as string : null) == p);
                            var argName = existing != null ? existing["as"] as string : Schemas.VarBase(p);
                            if (existing == null)
                            {
                                steps.Insert(i, new Dictionary<string, object> { { "op", "create" }, { "as", argName }, { "type", p } });
                                i++; insertAt++;
                            }
                            args.Add(new Dictionary<string, object> { { "ref", argName } });
                        }
                        steps.Insert(insertAt, new Dictionary<string, object> { { "op", "call" }, { "target", name }, { "method", init }, { "args", args } });
                    }
                }
            }
        }

        /// <summary>
        /// 열거형 매개변수 자리에 값 이름을 문자열로 쓴 인자("Raw")를 {"enum": "ProcessState", "name": "Raw"} 로 바꾼다.
        /// 카탈로그의 그 열거형 값 목록에 있는 이름일 때만 바꾼다.
        /// </summary>
        public static void FixEnumStrings(object parsed, ApiCatalog catalog)
        {
            var root = parsed as Dictionary<string, object>;
            if (root == null || catalog == null || !(root.TryGetValue("cases", out var cs) && cs is List<object> cases)) return;
            foreach (var c in cases.OfType<Dictionary<string, object>>())
            {
                if (!(c.TryGetValue("steps", out var st) && st is List<object> steps)) continue;
                var types = new Dictionary<string, string>();
                foreach (var step in steps.OfType<Dictionary<string, object>>())
                {
                    var op = step.TryGetValue("op", out var o) ? o as string : null;
                    if (op == "create" && step.TryGetValue("as", out var a) && a is string an && step.TryGetValue("type", out var t) && t is string tn) types[an] = tn;
                    // 열거형 멤버를 문자열과 비교하면 늘 다르다(v54 COOK-003: State 를 "Chopped" 와 비교). 값 이름이면 열거형 값으로 바꾼다.
                    if ((op == "expect" || op == "assume") && step.TryGetValue("expected", out var ev) && ev is string es
                        && step.TryGetValue("actual", out var acv) && acv is Dictionary<string, object> ac
                        && ac.TryGetValue("target", out var atg) && atg is string ats && types.TryGetValue(ats, out var acls)
                        && ac.TryGetValue("member", out var amv) && amv is string ams)
                    {
                        var am = catalog.FindMember(acls, ams);
                        var at = am?.Signature?.Split(new[] { ' ', '{' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                        var evs = at != null ? catalog.EnumValues(at) : null;
                        if (evs != null && evs.Contains(es)) step["expected"] = new Dictionary<string, object> { { "enum", at }, { "name", es } };
                    }
                    if ((op != "call" && op != "invokePrivate") || !(step.TryGetValue("args", out var av) && av is List<object> args)) continue;

                    string cls = null;
                    if (step.TryGetValue("static", out var sv) && sv is bool sb && sb) cls = step.TryGetValue("type", out var st2) ? st2 as string : null;
                    else if (step.TryGetValue("target", out var tg) && tg is string tgs) types.TryGetValue(tgs, out cls);
                    var method = step.TryGetValue("method", out var mv) ? mv as string : null;
                    var m = cls != null && method != null ? catalog.FindMember(cls, method) : null;
                    var pars = AllParamTypes(m?.Signature);
                    if (pars == null) continue;
                    for (var i = 0; i < args.Count && i < pars.Count; i++)
                    {
                        var values = catalog.EnumValues(pars[i]);
                        if (args[i] is string sval && values != null && values.Contains(sval))
                            args[i] = new Dictionary<string, object> { { "enum", pars[i] }, { "name", sval } };
                        // 열거형 자리에 쓴 정수는 선언 순서의 값으로 본다(카탈로그 values 는 선언 순서).
                        else if (args[i] is double dv && values != null && dv == Math.Floor(dv) && dv >= 0 && dv < values.Count)
                            args[i] = new Dictionary<string, object> { { "enum", pars[i] }, { "name", values.ElementAt((int)dv) } };
                    }
                }
            }
        }

        private static List<string> AllParamTypes(string signature)
        {
            if (string.IsNullOrEmpty(signature)) return null;
            var open = signature.IndexOf('(');
            var close = signature.LastIndexOf(')');
            if (open < 0 || close < open) return null;
            var inner = signature.Substring(open + 1, close - open - 1).Trim();
            if (inner.Length == 0) return new List<string>();
            return inner.Split(',').Select(p => p.Split('=')[0].Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                .Select(w => w.Length >= 2 ? (w[0] == "out" || w[0] == "ref" || w[0] == "in" ? w[1] : w[0]) : "").ToList();
        }

        /// <summary>
        /// 실행 결과 메시지에 EditMode Destroy 오류 로그가 찍혔다고 나오면(예상하지 못한 로그로 시험이 실패),
        /// 다시 만든 case 에 그 로그를 예상하는 expectLog 가 없을 때 맨 앞에 넣는다. 실제 실행에서 본 사실만 반영한다.
        /// </summary>
        public static void ExpectLogsSeenAtRuntime(object parsed, string runtimeMessage)
        {
            const string destroy = "Destroy may not be called from edit mode";
            if (runtimeMessage == null || runtimeMessage.IndexOf(destroy, StringComparison.Ordinal) < 0) return;
            var root = parsed as Dictionary<string, object>;
            if (root == null || !(root.TryGetValue("cases", out var cs) && cs is List<object> cases)) return;
            foreach (var c in cases.OfType<Dictionary<string, object>>())
            {
                if (!(c.TryGetValue("steps", out var st) && st is List<object> steps)) continue;
                if (steps.OfType<Dictionary<string, object>>().Any(x => (x.TryGetValue("op", out var o) ? o as string : null) == "expectLog")) continue;
                steps.Insert(0, new Dictionary<string, object> { { "op", "expectLog" }, { "pattern", destroy }, { "level", "Error" } });
            }
        }

        /// <summary>시그니처에서 기본값 없는 매개변수의 형식 목록. 읽지 못하면 null.</summary>
        private static List<string> RequiredParamTypes(string signature)
        {
            if (string.IsNullOrEmpty(signature)) return null;
            var open = signature.IndexOf('(');
            var close = signature.LastIndexOf(')');
            if (open < 0 || close < open) return null;
            var inner = signature.Substring(open + 1, close - open - 1).Trim();
            if (inner.Length == 0) return new List<string>();
            var list = new List<string>();
            foreach (var part in inner.Split(','))
            {
                if (part.Contains("=")) continue;
                var words = part.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length < 2 || words[0] == "out" || words[0] == "ref" || words[0] == "params") return null;
                list.Add(words[0]);
            }
            return list;
        }

        private static object AsRef(object value, HashSet<string> objects) =>
            value is string s && objects.Contains(s) ? new Dictionary<string, object> { { "ref", s } } : value;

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
            bool allowUnconvertible = true, bool allowDeltaTime = true, ICollection<string> privateWhitelist = null, bool publicOnly = false,
            ICollection<string> staticOnlyClasses = null)
        {
            var idx = new List<object> { (double)designIndex };
            if (staticOnlyClasses != null && staticOnlyClasses.Count > 0)
                classes = classes.Where(c => !staticOnlyClasses.Contains(c)).Concat(staticOnlyClasses.Select(c => "static:" + c)).ToList();
            var caseSchema = Case(catalog, classes, autoEvidence, idx, allowDeltaTime, privateWhitelist, publicOnly);
            var branches = new List<object>
            {
                reasoning ? Obj(O("reasoning", Str(700), "case", caseSchema), "reasoning", "case") : Obj(O("case", caseSchema), "case"),
            };
            if (allowUnconvertible)
                branches.Add(reasoning ? Obj(O("reasoning", Str(700), "unconvertible", Str(300)), "reasoning", "unconvertible") : Obj(O("unconvertible", Str()), "unconvertible"));
            var root = branches.Count == 1 ? (Dictionary<string, object>)branches[0] : O("anyOf", branches);
            return Json.ReSerialize(root);
        }

        private static Dictionary<string, object> Case(ApiCatalog catalog, IList<string> classes, bool autoEvidence, List<object> designIndexes,
            bool allowDeltaTime = true, ICollection<string> privateWhitelist = null, bool publicOnly = false)
        {
            var steps = Steps(catalog, classes, autoEvidence, allowDeltaTime, privateWhitelist, publicOnly);
            return Obj(O(
                    "name", O("type", "string", "pattern", "^[A-Za-z][A-Za-z0-9_]{2,80}$", "maxLength", 81.0),
                    "pattern", En(ExecPlanValidator.Patterns),
                    "designIndex", O("enum", designIndexes),
                    "steps", O("type", "array", "items", steps, "minItems", 2.0, "maxItems", 24.0)),
                "name", "pattern", "designIndex", "steps");
        }

        /// <summary>변수 이름 규칙: 클래스 이름의 첫 글자를 소문자로(IngredientItem → ingredientItem), 같은 클래스 두 번째부터는 뒤에 2, 3.</summary>
        public static string VarBase(string className) => char.ToLowerInvariant(className[0]) + className.Substring(1);

        private static Dictionary<string, object> VarOf(IEnumerable<string> classNames)
        {
            var alts = string.Join("|", classNames.Select(c => Regex.Escape(VarBase(c))).Distinct());
            return O("type", "string", "pattern", "^(" + alts + ")[2-3]?$", "maxLength", 40.0);
        }

        private static readonly Dictionary<string, object> ResultVar = O("type", "string", "pattern", "^result[2-5]?$", "maxLength", 7.0);
        private static readonly Dictionary<string, object> DtVar = O("type", "string", "pattern", "^dt[2-3]?$", "maxLength", 3.0);

        /// <summary>
        /// 단계 스키마. 변수 이름을 클래스에 묶어(ingredientItem 은 IngredientItem), 메서드, 필드, 멤버가 그 변수의 클래스 것만 나오게 한다.
        /// 작은 모델은 다른 객체의 필드를 주입하거나 다른 객체의 메서드를 부르는 실수가 가장 많았다.
        /// </summary>
        private static Dictionary<string, object> Steps(ApiCatalog catalog, IList<string> classes, bool autoEvidence, bool allowDeltaTime = true,
            ICollection<string> privateWhitelist = null, bool publicOnly = false)
        {
            // 비공개 메서드(리플렉션 호출)는 진입점 분석에 적힌 것만. 목록이 비어 있으면 제한하지 않는다.
            var whitelist = privateWhitelist != null && privateWhitelist.Count > 0 ? new HashSet<string>(privateWhitelist.Select(w => w.Split('.').Last())) : null;
            bool PrivOk(CatalogMember m) => whitelist == null || m.Names.Any(whitelist.Contains);
            // "static:클래스" 는 정적 메서드만 쓰는 클래스다(진입점이 모두 순수 계산 정적 메서드인 경우). 객체로 만들지 않는다.
            var staticOnly = classes.Where(c => c.StartsWith("static:", StringComparison.Ordinal)).Select(c => c.Substring(7)).ToList();
            classes = classes.Where(c => !c.StartsWith("static:", StringComparison.Ordinal)).ToList();
            var known = classes.Concat(staticOnly).Where(catalog.Has).Distinct().ToList();
            var objectClasses = classes.Where(catalog.Has).Distinct().Where(c => catalog.Get(c).IsCreatable).ToList();
            var components = objectClasses.Where(c => catalog.Get(c).Kind == "component").ToList();
            var anyObject = objectClasses.Count > 0 ? VarOf(objectClasses) : O("type", "string", "maxLength", 1.0);

            // 값으로 쓰는 참조도 변수의 클래스에 묶는다: {"ref": 객체 변수} 그대로이거나, 그 클래스의 공개 멤버만 member 로 읽는다.
            var refVariants = new List<object> { Obj(O("ref", objectClasses.Count > 0 ? AnyOf(VarOf(objectClasses), ResultVar) : ResultVar), "ref") };
            foreach (var name in objectClasses)
            {
                var readable = catalog.Chain(name).SelectMany(c => c.Members).Where(m => m.IsPublic && m.MemberKind != "method").SelectMany(m => m.Names).Distinct().ToList();
                if (readable.Count > 0) refVariants.Add(Obj(O("ref", VarOf(new[] { name }), "member", En(readable)), "ref", "member"));
            }
            var refValue = O("anyOf", refVariants);
            var value = Value(catalog, refValue);
            var args = O("type", "array", "items", value, "maxItems", 6.0);
            var variants = new List<object>();

            foreach (var name in objectClasses)
            {
                var cls = catalog.Get(name);
                var chain = catalog.Chain(name).ToList();
                var v = VarOf(new[] { name });

                // create: fields 에는 그 클래스의 공개 필드·쓰기 가능한 프로퍼티만, on 은 컴포넌트에만
                var settable = chain.SelectMany(c => c.Members)
                    .Where(m => m.IsPublic && (m.MemberKind == "field" || (m.MemberKind == "property" && IsSettable(m.Signature))))
                    .SelectMany(m => m.Names).Distinct().ToList();
                var props = O("op", En(new[] { "create" }), "as", v, "type", En(new[] { name }));
                // on 으로 붙일 수 있는 상대: 이 클래스를 RequireComponent 로 이미 자동 부착하는 클래스의 변수는 뺀다(두 번 붙이면 오류).
                var hosts = components.Where(h => h != name && !catalog.Get(h).Requires.Contains(name)).ToList();
                if (cls.Kind == "component" && hosts.Count > 0) props["on"] = VarOf(hosts);
                if (settable.Count > 0)
                {
                    var fp = new Dictionary<string, object>();
                    foreach (var f in settable) fp[f] = value;
                    props["fields"] = O("type", "object", "properties", fp, "additionalProperties", false);
                }
                variants.Add(Obj(props, "op", "as", "type"));

                if (cls.Kind == "component")
                    variants.Add(Obj(O("op", En(new[] { "awake" }), "target", v), "op", "target"));

                var inject = chain.SelectMany(c => c.Inject).SelectMany(f => f.Names).Distinct().ToList();
                // 진입점 분석이 'public 메서드로 바로 가능(A)'이면 비공개 주입과 호출을 빼서 공개 API 로만 준비하게 한다.
                if (inject.Count > 0 && !publicOnly)
                    variants.Add(Obj(O("op", En(new[] { "setField" }), "target", v, "field", En(inject), "value", value), "op", "target", "field", "value"));

                var methods = chain.SelectMany(c => c.Members).Where(m => m.MemberKind == "method" && !m.IsStatic).ToList();
                var pub = methods.Where(m => m.IsPublic).SelectMany(m => m.Names).Distinct().ToList();
                var priv = methods.Where(m => !m.IsPublic && PrivOk(m)).SelectMany(m => m.Names).Distinct().ToList();
                if (pub.Count > 0)
                    variants.Add(Obj(O("op", En(new[] { "call" }), "target", v, "method", En(pub), "args", args, "as", ResultVar), "op", "target", "method"));
                if (priv.Count > 0 && !publicOnly)
                    variants.Add(Obj(O("op", En(new[] { "invokePrivate" }), "target", v, "method", En(priv), "args", args, "as", ResultVar), "op", "target", "method"));
            }

            // static 메서드는 클래스 이름으로 부른다(만들 수 없는 클래스도 가능)
            foreach (var name in known)
            {
                var statics = catalog.Chain(name).SelectMany(c => c.Members).Where(m => m.MemberKind == "method" && m.IsStatic).ToList();
                var pub = statics.Where(m => m.IsPublic).SelectMany(m => m.Names).Distinct().ToList();
                var priv = statics.Where(m => !m.IsPublic && PrivOk(m)).SelectMany(m => m.Names).Distinct().ToList();
                var trueOnly = O("type", "boolean", "enum", new List<object> { true });
                if (pub.Count > 0)
                    variants.Add(Obj(O("op", En(new[] { "call" }), "static", trueOnly, "type", En(new[] { name }), "method", En(pub), "args", args, "as", ResultVar),
                        "op", "static", "type", "method"));
                if (priv.Count > 0 && !publicOnly)
                    variants.Add(Obj(O("op", En(new[] { "invokePrivate" }), "static", trueOnly, "type", En(new[] { name }), "method", En(priv), "args", args, "as", ResultVar),
                        "op", "static", "type", "method"));
            }

            // 측정한 deltaTime 은 Update 처럼 Time.deltaTime 을 직접 읽는 경로(B2)에만 쓴다. dt 를 인자로 받는 메서드는 숫자로 넘긴다.
            if (allowDeltaTime) variants.Add(Obj(O("op", En(new[] { "measureDt" }), "as", DtVar), "op", "as"));
            variants.Add(Obj(O("op", En(new[] { "expectLog" }), "pattern", Str(120), "level", En(new[] { "Error", "Warning", "Log" })), "op", "pattern"));

            // 읽을 대상: 객체 변수의 공개 프로퍼티·필드, 또는 호출 결과 변수 자체
            var actuals = new List<object> { Obj(O("target", ResultVar), "target") };
            foreach (var name in objectClasses)
            {
                var readable = catalog.Chain(name).SelectMany(c => c.Members).Where(m => m.IsPublic && m.MemberKind != "method").SelectMany(m => m.Names).Distinct().ToList();
                if (readable.Count > 0) actuals.Add(Obj(O("target", VarOf(new[] { name }), "member", En(readable)), "target", "member"));
            }
            var actual = O("anyOf", actuals);

            var noValue = new[] { "true", "false", "null", "notNull" };
            var withValue = new[] { "equal", "notEqual", "greater", "less", "greaterOrEqual", "lessOrEqual" };

            foreach (var op in new[] { "assume", "expect" })
            {
                var tail = op == "assume" ? new[] { "why" } : (autoEvidence ? new string[0] : new[] { "evidence" });
                Dictionary<string, object> P(params object[] kv)
                {
                    var p = O(kv);
                    foreach (var t in tail) p[t] = Str(200);
                    return p;
                }
                string[] R(params string[] r) => r.Concat(op == "expect" && !autoEvidence ? new[] { "evidence" } : new string[0]).ToArray();

                variants.Add(Obj(P("op", En(new[] { op }), "actual", actual, "is", En(noValue)), R("op", "actual", "is")));
                variants.Add(Obj(P("op", En(new[] { op }), "actual", actual, "is", En(withValue), "expected", value), R("op", "actual", "is", "expected")));
                variants.Add(Obj(P("op", En(new[] { op }), "actual", actual, "is", En(new[] { "approx" }), "expected", value, "tolerance", O("type", "number")),
                    R("op", "actual", "is", "expected", "tolerance")));
                if (op == "expect" && allowDeltaTime)
                    variants.Add(Obj(P("op", En(new[] { op }), "actual", actual, "is", En(new[] { "equal", "approx" }),
                            "expectedMinus", Obj(O("value", value, "dt", DtVar), "value", "dt"), "tolerance", O("type", "number")),
                        R("op", "actual", "is", "expectedMinus")));
            }

            return O("anyOf", variants);
        }

        private static Dictionary<string, object> AnyOf(params Dictionary<string, object>[] options) => O("anyOf", options.Cast<object>().ToList());

        private static bool IsSettable(string signature)
        {
            var sig = signature ?? "";
            return sig.Contains("set") && !sig.Contains("private set") && !sig.Contains("internal set") && !sig.Contains("protected set");
        }

        private static Dictionary<string, object> Value(ApiCatalog catalog, Dictionary<string, object> refValue)
        {
            var variants = new List<object>
            {
                O("type", "number"),
                O("type", "string", "maxLength", 120.0),
                O("type", "boolean"),
                refValue,
                Obj(O("vec3", O("type", "array", "items", O("type", "number"), "minItems", 3.0, "maxItems", 3.0)), "vec3"),
                Obj(O("expr", O("type", "string", "pattern", "^[0-9.+\\-*/() ]+$", "maxLength", 60.0)), "expr"),
            };

            foreach (var t in catalog.EnumTypeNames)
            {
                var names = catalog.EnumValues(t);
                variants.Add(Obj(O("enum", En(new[] { t }), "name", names != null && names.Count > 0 ? En(names) : Str(60)), "enum", "name"));
            }
            return O("anyOf", variants);
        }
    }
}
