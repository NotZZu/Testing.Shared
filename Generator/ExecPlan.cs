using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Testing.Shared.Generator
{
    public enum ValueKind { Number, Bool, String, Ref, Vec3, Enum, NameOf }

    /// <summary>계획 안에서 쓰는 값. 숫자, 문자열, 변수 참조, 열거형 같은 한정된 종류만 허용한다.</summary>
    public sealed class PlanValue
    {
        public ValueKind Kind;
        public double Number;
        public bool Bool;
        public string Text;        // String, NameOf
        public string RefName;     // Ref
        public string RefMember;   // Ref (선택)
        public double[] Vec;       // Vec3
        public string EnumType;    // Enum
        public string EnumName;    // Enum
    }

    public sealed class PlanStep
    {
        public string Op;
        public string As;
        public string Type;
        /// <summary>create 에서 새 컴포넌트를 붙일 기존 객체 변수. 없으면 새 오브젝트에 만든다.</summary>
        public string On;
        public string Target;
        public string Field;
        public string Method;
        public bool Static;
        public bool Backing;
        public List<PlanValue> Args = new List<PlanValue>();
        public List<KeyValuePair<string, PlanValue>> Fields = new List<KeyValuePair<string, PlanValue>>();
        public PlanValue Value;
        public string LogPattern;
        public string LogLevel;

        // expect
        public string ActualTarget;
        public string ActualMember;
        /// <summary>v71: actual.member 가 카탈로그의 주입 가능 필드(비공개)일 때 그 필드의 형식, 실제 필드 이름, Vector3 성분.</summary>
        public string ActualFieldType;
        public string ActualFieldName;
        public string ActualPart;
        public string Is;
        public PlanValue Expected;
        public PlanValue ExpectedMinusValue;
        public string ExpectedMinusDt;
        public double? Tolerance;
        public string Evidence;

        /// <summary>assume 에서 준비 상태를 확인하는 이유(선택).</summary>
        public string Why;
    }

    public sealed class PlanCase
    {
        public string Name;
        public string Pattern;
        public int DesignIndex = -1;
        public List<PlanStep> Steps = new List<PlanStep>();
    }

    /// <summary>코드로 옮길 수 없다고 모델이 표시한 TC 와 그 사유.</summary>
    public sealed class UnconvertibleItem
    {
        public int DesignIndex = -1;
        public string Reason;
    }

    /// <summary>2단계 결과: 요구사항 1건의 실행 계획. 템플릿 렌더러가 NUnit 코드로 바꾼다.</summary>
    public sealed class ExecPlan
    {
        public string RequirementId;
        public List<PlanCase> Cases = new List<PlanCase>();
        public List<UnconvertibleItem> Unconvertible = new List<UnconvertibleItem>();
    }

    public static class ExecPlanValidator
    {
        /// <summary>허용된 동작 어휘. 여기에 없는 op 는 거부한다.</summary>
        public static readonly string[] Ops = { "create", "awake", "setField", "call", "invokePrivate", "measureDt", "expectLog", "assume", "expect" };

        /// <summary>한 case 의 assume 상한. 검증을 assume 로 바꿔 시험이 실패하지 않게 만드는 일을 막는다.</summary>
        public const int MaxAssumes = 4;
        public const int MaxExpects = 5;

        public static readonly string[] Patterns = { "P1", "P2", "P3", "P4", "P5", "P6", "P7", "P8" };

        public static readonly string[] Comparisons =
            { "equal", "notEqual", "approx", "greater", "less", "greaterOrEqual", "lessOrEqual", "true", "false", "null", "notNull" };

        private static readonly string[] NeedsExpected =
            { "equal", "notEqual", "approx", "greater", "less", "greaterOrEqual", "lessOrEqual" };

        private static readonly Regex IdentRe = new Regex("^[a-z][A-Za-z0-9]{0,30}$");
        private static readonly Regex CaseNameRe = new Regex("^[A-Za-z][A-Za-z0-9_]{2,80}$");
        private static readonly Regex MemberRe = new Regex("^[A-Za-z_<][A-Za-z0-9_<>]*$");

        private static readonly HashSet<string> Reserved = new HashSet<string>
        {
            "abstract","as","base","bool","break","byte","case","catch","char","checked","class","const","continue","decimal","default",
            "delegate","do","double","else","enum","event","explicit","extern","false","finally","fixed","float","for","foreach","goto",
            "if","implicit","in","int","interface","internal","is","lock","long","namespace","new","null","object","operator","out",
            "override","params","private","protected","public","readonly","ref","return","sbyte","sealed","short","sizeof","stackalloc",
            "static","string","struct","switch","this","throw","true","try","typeof","uint","ulong","unchecked","unsafe","ushort","using",
            "virtual","void","volatile","while","var"
        };

        private sealed class Var
        {
            public string Kind;       // object | dt | result
            public string ClassName;  // object 일 때
            public string Group;      // 같은 게임 오브젝트에 붙은 컴포넌트 변수들의 묶음 이름(첫 변수 이름)
            public HashSet<string> SetFields = new HashSet<string>(); // 지금까지 setField 로 값을 넣은 필드
            public HashSet<string> CalledMethods = new HashSet<string>(); // 지금까지 call, invokePrivate 로 부른 메서드
        }

        /// <summary>같은 오브젝트(Group)에 지금까지 붙은 형식 이름 전체(RequireComponent 자동 부착, 기본 클래스, 인터페이스 포함).</summary>
        private static HashSet<string> ProvidedOnGroup(Dictionary<string, Var> vars, string group, ApiCatalog catalog)
        {
            var set = new HashSet<string>();
            foreach (var v in vars.Values)
                if (v.Kind == "object" && v.Group == group && v.ClassName != null)
                    catalog.CollectProvided(v.ClassName, set);
            return set;
        }

        public static ValidationResult Validate(object json, string expectedRequirementId, int designCount,
            ApiCatalog catalog, string corpus, out ExecPlan plan)
        {
            var result = new ValidationResult();
            var c = new Checker(result);
            plan = null;

            var root = c.Object(json, "$", new[] { "requirementId", "cases" }, new[] { "unconvertible" });
            if (root == null) return result;

            var normalizedCorpus = SpecText.Normalize(corpus);
            var parsed = new ExecPlan { RequirementId = c.String(root, "requirementId", "$") };
            if (parsed.RequirementId != null && parsed.RequirementId != expectedRequirementId)
                result.Add("$.requirementId", "요청한 요구사항(" + expectedRequirementId + ")과 다르다: " + parsed.RequirementId);

            var cases = c.Array(root, "cases", "$", 0, 20);
            var usedIndexes = new HashSet<int>();
            if (cases != null)
            {
                var names = new HashSet<string>();
                for (var i = 0; i < cases.Count; i++)
                {
                    var path = "cases[" + i + "]";
                    var pc = ValidateCase(cases[i], path, designCount, catalog, normalizedCorpus, result, c);
                    if (pc == null) continue;

                    if (pc.Name != null && !names.Add(pc.Name))
                        result.Add(path + ".name", "시험 이름이 중복된다: " + pc.Name);
                    parsed.Cases.Add(pc);
                    if (pc.DesignIndex >= 0) usedIndexes.Add(pc.DesignIndex);
                }
            }

            if (root.ContainsKey("unconvertible"))
            {
                var uncList = c.Array(root, "unconvertible", "$", 0, 50);
                if (uncList != null)
                {
                    for (var i = 0; i < uncList.Count; i++)
                    {
                        var path = "unconvertible[" + i + "]";
                        var uo = c.Object(uncList[i], path, new[] { "designIndex", "reason" }, new string[0]);
                        if (uo == null) continue;
                        var idx = c.Int(uo, "designIndex", path);
                        var reason = c.String(uo, "reason", path);
                        if (idx == null || reason == null) continue;
                        if (idx.Value >= designCount) { result.Add(path + ".designIndex", "TC 설계는 " + designCount + "개인데 " + idx.Value + " 를 가리킨다"); continue; }
                        if (usedIndexes.Contains(idx.Value)) { result.Add(path + ".designIndex", "이미 case 로 만들었거나 중복이다. TC 하나는 case 이거나 변환 불가 중 하나여야 한다"); continue; }
                        if (reason.Trim().Length < 5 || reason.Length > 300) { result.Add(path + ".reason", "사유는 5자 이상 300자 이하의 한 문장이어야 한다"); continue; }
                        usedIndexes.Add(idx.Value);
                        parsed.Unconvertible.Add(new UnconvertibleItem { DesignIndex = idx.Value, Reason = reason.Trim() });
                    }
                }
            }

            if (result.IsValid && parsed.Cases.Count == 0 && parsed.Unconvertible.Count == 0)
                result.Add("$.cases", "case 가 없으면 unconvertible 에 변환 불가 TC 와 사유를 적어야 한다");

            if (result.IsValid) plan = parsed;
            return result;
        }

        private static PlanCase ValidateCase(object value, string path, int designCount, ApiCatalog catalog,
            string corpus, ValidationResult result, Checker c)
        {
            var o = c.Object(value, path, new[] { "name", "pattern", "steps" }, new[] { "designIndex" });
            if (o == null) return null;

            var pc = new PlanCase { Name = c.String(o, "name", path), Pattern = c.String(o, "pattern", path) };

            if (pc.Name != null && !CaseNameRe.IsMatch(pc.Name))
                result.Add(path + ".name", "C# 메서드 이름 형식이 아니다(영문으로 시작, 영문·숫자·밑줄 3~81자): " + pc.Name);
            if (pc.Pattern != null && Array.IndexOf(Patterns, pc.Pattern) < 0)
                result.Add(path + ".pattern", "허용값이 아니다(" + string.Join(", ", Patterns) + "): " + pc.Pattern);

            if (o.TryGetValue("designIndex", out var di))
            {
                if (di is double d && d == Math.Floor(d) && d >= 0)
                {
                    pc.DesignIndex = (int)d;
                    if (designCount > 0 && pc.DesignIndex >= designCount)
                        result.Add(path + ".designIndex", "1단계 TC 는 " + designCount + "개인데 " + pc.DesignIndex + " 를 가리킨다");
                }
                else result.Add(path + ".designIndex", "0 이상의 정수여야 한다");
            }

            var steps = c.Array(o, "steps", path, 1, 40);
            if (steps == null) return pc;

            var vars = new Dictionary<string, Var>();
            var hasMeasure = false;
            var expectCount = 0;
            var counts = new Dictionary<string, int>();
            var meaning = new MeaningState();

            for (var i = 0; i < steps.Count; i++)
            {
                var sp = path + ".steps[" + i + "]";
                var step = ValidateStep(steps[i], sp, catalog, vars, corpus, hasMeasure, result, c);
                if (step == null) continue;

                if (step.Op == "expect" && expectCount == 0)
                {
                    // 카탈로그 create 설명이 요구하는 초기화(예: IngredientItem.Initialize)를 확인 전에 불렀는지 본다.
                    foreach (var kv in vars)
                    {
                        if (kv.Value.Kind != "object" || kv.Value.ClassName == null) continue;
                        foreach (var init in catalog.InitMethodsOf(kv.Value.ClassName))
                            if (!kv.Value.CalledMethods.Contains(init))
                                result.Add(sp, kv.Key + " 는 만든 뒤 " + init + " 를 불러야 쓸 수 있다(카탈로그 생성 방법). 확인 전에 call 로 부른다");
                    }
                }

                if (step.Op == "assume" && expectCount > 0)
                    result.Add(sp, "assume 는 준비 단계 확인용이라 첫 expect 보다 앞에 둔다. 검증하려는 결과는 expect 로 쓴다");

                pc.Steps.Add(step);
                counts[step.Op] = (counts.TryGetValue(step.Op, out var n) ? n : 0) + 1;
                if (step.Op == "measureDt") hasMeasure = true;
                if (step.Op == "expect") expectCount++;
                CheckMeaning(step, i, sp, catalog, vars, meaning, result);
            }

            if (expectCount == 0) result.Add(path + ".steps", "검증(expect)이 하나도 없다");
            if (expectCount > MaxExpects)
                result.Add(path + ".steps", "expect 는 한 case 에 " + MaxExpects + "개까지만 쓴다. TC 하나는 검증 포인트 하나만 다룬다");
            var seenSteps = new HashSet<string>();
            for (var k = 0; k < steps.Count; k++)
            {
                var key = Json.ReSerialize(steps[k]);
                if ((steps[k] as Dictionary<string, object>)?.TryGetValue("op", out var kop) == true && (kop as string == "expect" || kop as string == "call" || kop as string == "invokePrivate")
                    && !seenSteps.Add(key) && !key.Contains("\"as\""))
                {
                    if (kop as string == "expect") { result.Add(path + ".steps[" + k + "]", "앞과 똑같은 expect 를 되풀이한다"); break; }
                }
            }
            if (counts.TryGetValue("assume", out var assumeCount) && assumeCount > MaxAssumes)
                result.Add(path + ".steps", "assume 는 한 case 에 " + MaxAssumes + "개까지만 쓴다. 준비 확인이 검증을 대신하면 안 된다");

            string[] needs = null;
            switch (pc.Pattern)
            {
                case "P1": needs = new[] { "call" }; break;
                case "P2": needs = new[] { "setField" }; break;
                case "P3": needs = new[] { "invokePrivate" }; break;
                case "P4": needs = new[] { "measureDt" }; break;
                case "P7": needs = new[] { "expectLog" }; break;
            }

            if (needs != null)
                foreach (var need in needs)
                    if (!counts.ContainsKey(need))
                        result.Add(path + ".pattern", pc.Pattern + " 패턴은 '" + need + "' 단계가 필요한데 없다");

            if (pc.Pattern == "P6" && !pc.Steps.Any(s => s.Op == "create" && s.Type == "FakeIntentSource"))
                result.Add(path + ".pattern", "P6 패턴은 FakeIntentSource 를 만들어야 한다");

            return pc;
        }

        // ---------------------------------------------------------------- 뜻이 없는 시험 거르기

        private sealed class MeaningState
        {
            public readonly Dictionary<string, int> MeasureAt = new Dictionary<string, int>();       // dt 변수 → measureDt 위치
            public int LastDtReadingCall = -1;                                                         // Time.deltaTime 을 읽는 메서드를 부른 마지막 위치
            public int LastAction = -1;                                                                // call, invokePrivate, awake 의 마지막 위치
            public readonly Dictionary<string, int> InjectedAt = new Dictionary<string, int>();      // "변수.멤버" → setField 위치
        }

        /// <summary>
        /// 검증은 통과하지만 무엇도 확인하지 못하는 계획을 거른다.
        /// (1) expectedMinus 로 '시작값 - dt' 를 기대하면서 그 사이에 Time.deltaTime 을 읽는 메서드를 부르지 않은 경우: 값이 줄어들 이유가 없다.
        /// (2) setField 로 넣은 값을 아무 동작 없이 그대로 expect 하는 경우: 주입만 확인하는 동어반복이다.
        /// </summary>
        private static void CheckMeaning(PlanStep step, int index, string path, ApiCatalog catalog, Dictionary<string, Var> vars,
            MeaningState st, ValidationResult result)
        {
            switch (step.Op)
            {
                case "measureDt":
                    if (step.As != null) st.MeasureAt[step.As] = index;
                    return;
                case "setField":
                    if (step.Value != null && step.Value.Kind == ValueKind.Ref && step.Value.RefName == step.Target)
                        result.Add(path + ".value", "주입할 값이 같은 객체 " + step.Target + " 에서 나온다. 다른 객체나 상수를 넣는다");
                    if (step.Target != null && step.Field != null)
                    {
                        var member = step.Field.StartsWith("<", StringComparison.Ordinal) && step.Field.Contains(">")
                            ? step.Field.Substring(1, step.Field.IndexOf('>') - 1)
                            : step.Field;
                        st.InjectedAt[step.Target + "." + member] = index;
                    }
                    return;
                case "call":
                case "invokePrivate":
                case "awake":
                {
                    st.LastAction = index;
                    if (step.Op == "awake" || step.Method == null) return;
                    string cls = null;
                    if (step.Static) cls = step.Type;
                    else if (step.Target != null && vars.TryGetValue(step.Target, out var v)) cls = v.ClassName;
                    var m = cls != null ? catalog.FindMember(cls, step.Method) : null;
                    if (m != null && m.ReadsDeltaTime) st.LastDtReadingCall = index;
                    return;
                }
                case "expect":
                {
                    if (step.ExpectedMinusDt != null && st.MeasureAt.TryGetValue(step.ExpectedMinusDt, out var at) && st.LastDtReadingCall < at)
                        result.Add(path + ".expectedMinus", "'시작값 - dt' 를 기대하려면 measureDt 뒤에 Time.deltaTime 을 읽는 메서드(카탈로그에 '(Time.deltaTime 을 읽음)' 표시)를 불러야 한다. 지금은 값이 줄어들 이유가 없다");
                    if (step.ActualTarget != null && step.ActualMember != null
                        && st.InjectedAt.TryGetValue(step.ActualTarget + "." + step.ActualMember.Split('.')[0], out var inj) && st.LastAction < inj)
                        result.Add(path + ".actual", "setField 로 넣은 " + step.ActualMember + " 값을 동작 없이 그대로 확인한다. 검증할 동작(call, invokePrivate)을 거친 뒤의 결과를 expect 한다");
                    return;
                }
            }
        }

        private static PlanStep ValidateStep(object value, string path, ApiCatalog catalog, Dictionary<string, Var> vars,
            string corpus, bool hasMeasure, ValidationResult result, Checker c)
        {
            var obj = value as Dictionary<string, object>;
            if (obj == null)
            {
                result.Add(path, "객체여야 하는데 " + JsonRead.TypeName(value) + " 이다");
                return null;
            }

            if (!obj.TryGetValue("op", out var opValue) || !(opValue is string op))
            {
                result.Add(path + ".op", "op 문자열이 필요하다");
                return null;
            }

            if (Array.IndexOf(Ops, op) < 0)
            {
                result.Add(path + ".op", "허용되지 않는 동작이다: " + op + " (허용: " + string.Join(", ", Ops) + ")");
                return null;
            }

            var step = new PlanStep { Op = op };
            switch (op)
            {
                case "create": return ValidateCreate(obj, path, catalog, vars, step, result, c);
                case "awake": return ValidateAwake(obj, path, catalog, vars, step, result, c);
                case "setField": return ValidateSetField(obj, path, catalog, vars, step, result, c);
                case "call": return ValidateCall(obj, path, catalog, vars, step, result, c);
                case "invokePrivate": return ValidateInvokePrivate(obj, path, catalog, vars, hasMeasure, step, result, c);
                case "measureDt":
                    if (c.Object(obj, path, new[] { "op", "as" }, new string[0]) == null) return null;
                    step.As = c.String(obj, "as", path);
                    Define(vars, step.As, new Var { Kind = "dt" }, path + ".as", result);
                    return step;
                case "expectLog":
                    if (c.Object(obj, path, new[] { "op", "pattern" }, new[] { "level" }) == null) return null;
                    step.LogPattern = c.String(obj, "pattern", path);
                    step.LogLevel = obj.ContainsKey("level") ? c.String(obj, "level", path) : "Error";
                    if (step.LogLevel != null && step.LogLevel != "Error" && step.LogLevel != "Warning" && step.LogLevel != "Log")
                        result.Add(path + ".level", "Error, Warning, Log 중 하나여야 한다");
                    return step;
                case "assume": return ValidateExpect(obj, path, catalog, vars, corpus, step, result, c);
                default: return ValidateExpect(obj, path, catalog, vars, corpus, step, result, c);
            }
        }

        private static PlanStep ValidateCreate(Dictionary<string, object> obj, string path, ApiCatalog catalog,
            Dictionary<string, Var> vars, PlanStep step, ValidationResult result, Checker c)
        {
            if (c.Object(obj, path, new[] { "op", "as", "type" }, new[] { "fields", "on" }) == null) return null;
            step.As = c.String(obj, "as", path);
            step.Type = c.String(obj, "type", path);

            var cls = catalog.Get(step.Type);
            string hostGroup = null;
            if (step.Type != null)
            {
                if (cls == null) result.Add(path + ".type", "카탈로그에 없는 클래스다: " + step.Type);
                else if (!cls.IsCreatable) result.Add(path + ".type", step.Type + " 는 직접 만들 수 없는 종류(" + cls.Kind + ")다. 구체 클래스를 쓴다");
            }

            if (obj.ContainsKey("on"))
            {
                step.On = c.String(obj, "on", path);
                if (cls != null && cls.Kind != "component")
                    result.Add(path + ".on", step.Type + " 는 컴포넌트가 아니라 다른 오브젝트에 붙일 수 없다");
                var host = RequireObject(vars, step.On, path + ".on", result);
                if (host != null)
                {
                    var hostCls = catalog.Get(host.ClassName);
                    if (hostCls != null && hostCls.Kind != "component")
                        result.Add(path + ".on", step.On + " 는 컴포넌트 변수가 아니다(" + hostCls.Kind + ")");
                    else
                    {
                        hostGroup = host.Group ?? step.On;

                        // 같은 형식이 이미 그 오브젝트에 있으면 또 붙이지 않는다. RequireComponent 로 자동 부착된 것도 포함한다.
                        if (step.Type != null && cls != null)
                        {
                            var already = ProvidedOnGroup(vars, hostGroup, catalog);
                            if (already.Contains(step.Type))
                                result.Add(path + ".type", step.Type + " 는 " + step.On + " 가 있는 오브젝트에 이미 붙어 있다(직접 붙였거나 RequireComponent 로 자동 부착됨). "
                                    + "또 붙이지 않는다. 그 컴포넌트를 변수로 쓰려면 먼저 그것을 만들고, 이어서 본체를 그 변수에 on 으로 붙인다");
                        }
                    }
                }
            }

            if (obj.TryGetValue("fields", out var fv))
            {
                var fo = fv as Dictionary<string, object>;
                if (fo == null) result.Add(path + ".fields", "객체여야 한다");
                else
                {
                    foreach (var kv in fo)
                    {
                        var fp = path + ".fields." + kv.Key;
                        var member = cls != null ? catalog.FindMember(step.Type, kv.Key) : null;
                        if (cls != null && (member == null || !member.IsPublic || member.MemberKind == "method"))
                            result.Add(fp, step.Type + " 의 공개 필드·프로퍼티 목록에 없다");
                        var v = ParseValue(kv.Value, fp, vars, catalog, result);
                        if (v != null) step.Fields.Add(new KeyValuePair<string, PlanValue>(kv.Key, v));
                    }
                }
            }

            Define(vars, step.As, new Var { Kind = "object", ClassName = step.Type, Group = hostGroup ?? step.As }, path + ".as", result);
            return step;
        }

        /// <summary>
        /// 메서드가 읽는 주입 필드(needsSet)를 호출 전에 setField 로 넣었는지 본다.
        /// 넣지 않으면 메서드는 기본값(0, null)을 읽어 시험이 우연히 통과하거나 엉뚱하게 실패한다.
        /// </summary>
        private static void CheckNeedsSet(CatalogMember member, Var target, string targetName, string path, ValidationResult result)
        {
            if (member == null || target == null || member.NeedsSet.Count == 0) return;
            foreach (var field in member.NeedsSet)
                if (!target.SetFields.Contains(field))
                    result.Add(path + ".method", member.Name + " 는 " + field + " 를 읽는다. 호출 전에 " + targetName + " 에 setField 로 " + field
                        + " 값을 먼저 넣는다(awake 나 다른 필드로는 채워지지 않는다)");
        }

        /// <summary>
        /// 멤버를 읽기 전에 만들어 둬야 하는 상태(needsState)를 같은 오브젝트에서 만들었는지 본다.
        /// 만들지 않고 expect 하면 기본 상태를 읽어 시험이 조건 미충족으로 실패하거나 우연히 통과한다.
        /// </summary>
        private static void CheckNeedsState(CatalogMember member, Var target, Dictionary<string, Var> vars,
            ApiCatalog catalog, string path, ValidationResult result)
        {
            if (member == null || target == null || member.NeedsState.Count == 0) return;
            foreach (var need in member.NeedsState)
            {
                var met = false;
                foreach (var via in need.Via)
                {
                    foreach (var v in vars.Values)
                    {
                        if (v.Kind != "object" || v.ClassName == null || v.Group != target.Group) continue;
                        if (v.ClassName != via.Type && !catalog.IsKindOf(v.ClassName, via.Type)) continue;
                        if (via.Method != null && v.CalledMethods.Contains(via.Method)) met = true;
                        if (via.Field != null && v.SetFields.Contains(via.Field)) met = true;
                    }
                }

                if (!met)
                    result.Add(path + ".actual.member", member.Name + " 를 읽으려면 먼저 상태를 만들어야 한다: " + need.Describe
                        + ". expect 앞에 " + string.Join(" 또는 ", need.Via.Select(x => "같은 오브젝트의 " + x.Label))
                        + " 단계를 둔다. 짝 컴포넌트가 자동으로 붙는 클래스면 그 컴포넌트를 create 로 먼저 만들어 변수로 잡고 본체를 on 으로 붙인다");
            }
        }

        private static PlanStep ValidateAwake(Dictionary<string, object> obj, string path, ApiCatalog catalog,
            Dictionary<string, Var> vars, PlanStep step, ValidationResult result, Checker c)
        {
            if (c.Object(obj, path, new[] { "op", "target" }, new string[0]) == null) return null;
            step.Target = c.String(obj, "target", path);

            var v = RequireObject(vars, step.Target, path + ".target", result);
            if (v == null) return step;

            var cls = catalog.Get(v.ClassName);
            if (cls != null && cls.Kind != "component")
            {
                result.Add(path + ".target", step.Target + " 는 컴포넌트가 아니라 Awake 를 실행할 수 없다(" + cls.Kind + ")");
                return step;
            }

            // 카탈로그가 수명주기를 밝힌 클래스는 Awake/OnEnable 이 있을 때만 쓸 수 있다. 밝히지 않았으면(null) 막지 않는다.
            var lifecycle = catalog.LifecycleOf(v.ClassName);
            if (lifecycle != null && !lifecycle.Contains("Awake") && !lifecycle.Contains("OnEnable"))
                result.Add(path + ".target", v.ClassName + " 는 카탈로그에 Awake/OnEnable 이 없다. awake 단계가 필요 없다");

            v.CalledMethods.Add("Awake");

            // needs: awake 전에 같은 오브젝트에 있어야 하는 형식. 없으면 게임 코드가 오류 로그를 남기거나 예외를 던진다.
            var needs = catalog.NeedsOf(v.ClassName);
            if (needs.Count > 0)
            {
                var provided = ProvidedOnGroup(vars, v.Group ?? step.Target, catalog);
                foreach (var need in needs)
                {
                    if (provided.Contains(need)) continue;
                    var impls = catalog.Classes.Where(k => k.IsCreatable && (k.Name == need || k.Implements.Contains(need))).Select(k => k.Name).ToList();
                    result.Add(path + ".target", v.ClassName + " 의 Awake 는 같은 오브젝트에 " + need + " 가 있어야 한다. 이 awake 앞에서 "
                        + step.Target + " 에 붙이지 않았다" + (impls.Count > 0 ? ". 붙일 수 있는 클래스: " + string.Join(", ", impls) : "")
                        + ". create 의 on 으로 " + step.Target + " 에 먼저 붙인다(필드를 setField 로 넣는 것으로는 Awake 가 실행될 때의 검사를 피할 수 없다)");
                }
            }

            return step;
        }

        private static PlanStep ValidateSetField(Dictionary<string, object> obj, string path, ApiCatalog catalog,
            Dictionary<string, Var> vars, PlanStep step, ValidationResult result, Checker c)
        {
            if (c.Object(obj, path, new[] { "op", "target", "field", "value" }, new[] { "backing" }) == null) return null;
            step.Target = c.String(obj, "target", path);
            step.Field = c.String(obj, "field", path);
            if (obj.TryGetValue("backing", out var b) && b is bool bb) step.Backing = bb;

            var v = RequireObject(vars, step.Target, path + ".target", result);
            if (v != null && step.Field != null && catalog.FindInjectField(v.ClassName, step.Field) == null)
            {
                var pub = catalog.FindMember(v.ClassName, step.Field);
                if (pub != null && pub.IsPublic && pub.MemberKind == "field")
                    result.Add(path + ".field", step.Field + " 는 " + v.ClassName + " 의 공개 필드라 setField 로 넣지 않는다. 만들 때 create 의 fields 에 넣는다: "
                        + "{\"op\":\"create\",\"as\":\"" + step.Target + "\",\"type\":\"" + v.ClassName + "\",\"fields\":{\"" + step.Field + "\": 값}}");
                else
                    result.Add(path + ".field", v.ClassName + " 의 주입 가능 필드 목록에 없다: " + step.Field);
            }

            if (v != null && step.Field != null) v.SetFields.Add(step.Field);

            step.Value = ParseValue(obj["value"], path + ".value", vars, catalog, result);

            // 값의 종류가 필드 형식과 맞는지 본다(숫자를 GameObject 필드에 넣는 식의 계획은 실행하면 반드시 실패한다).
            var injectField = v != null && step.Field != null ? catalog.FindInjectField(v.ClassName, step.Field) : null;
            if (injectField != null && step.Value != null)
            {
                var problem = TypeMismatch(injectField.Type, step.Value, vars, catalog);
                if (problem != null) result.Add(path + ".value", step.Field + " 는 " + injectField.Type + " 형식이다. " + problem);
            }
            return step;
        }

        private static readonly HashSet<string> NumericTypes = new HashSet<string> { "float", "int", "double", "long", "short", "byte", "uint" };

        /// <summary>주입 값과 필드 형식이 분명히 맞지 않으면 그 설명을, 맞거나 판단할 수 없으면 null 을 돌려준다.</summary>
        private static string TypeMismatch(string fieldType, PlanValue value, Dictionary<string, Var> vars, ApiCatalog catalog)
        {
            if (string.IsNullOrEmpty(fieldType)) return null;
            var t = fieldType.Trim();
            var numeric = NumericTypes.Contains(t);
            switch (value.Kind)
            {
                case ValueKind.Number: return numeric ? null : "숫자를 넣을 수 없다";
                case ValueKind.Bool: return t == "bool" ? null : "참거짓 값을 넣을 수 없다";
                case ValueKind.String: return t == "string" ? null : "문자열을 넣을 수 없다";
                case ValueKind.Vec3: return t == "Vector3" ? null : "vec3 을 넣을 수 없다";
                case ValueKind.Ref:
                    if (value.RefMember != null)
                    {
                        // 멤버의 형식은 카탈로그 시그니처의 첫 낱말(예: "float {get; private set}")로 본다.
                        if (!vars.TryGetValue(value.RefName, out var mv) || mv.ClassName == null) return null;
                        var member = catalog.FindMember(mv.ClassName, value.RefMember);
                        var mt = member?.Signature?.Split(new[] { ' ', '{' }, StringSplitOptions.RemoveEmptyEntries)
                            .FirstOrDefault(w => !Modifiers.Contains(w));
                        if (string.IsNullOrEmpty(mt)) return null;
                        var memberNumeric = NumericTypes.Contains(mt);
                        if (numeric != memberNumeric && (numeric || memberNumeric || t == "bool" || mt == "bool"))
                            return mv.ClassName + "." + value.RefMember + " 는 " + mt + " 형식이다";
                        if ((t == "bool") != (mt == "bool")) return mv.ClassName + "." + value.RefMember + " 는 " + mt + " 형식이다";
                        if (catalog.Has(t) && catalog.Has(mt) && !catalog.IsKindOf(mt, t)) return mv.ClassName + "." + value.RefMember + " 는 " + mt + " 형식이다";
                        // 인터페이스 자리(카탈로그 클래스가 구현한다고 밝힌 형식)에 다른 형식 멤버를 넘기면 실행 중 형 변환 오류가 난다
                        if (mt != t && !(catalog.Has(mt) && catalog.IsKindOf(mt, t)) && catalog.Classes.Any(k => k.Implements.Contains(t)))
                            return mv.ClassName + "." + value.RefMember + " 는 " + mt + " 형식이다. " + t + " 자리에는 " + t + " 를 구현한 객체 변수를 그대로 넣는다"
                                + (catalog.IsKindOf(mv.ClassName, t) ? ": {\"ref\":\"" + value.RefName + "\"}" : "");
                        // 클래스 자리에 컬렉션이나 값 형식 멤버를 넘기면 컴파일되지 않는다
                        // v64: 열거형 멤버(IngredientDefinition.Type)를 클래스 자리에 넘긴 계획이 검증을 통과해 생성 파일 전체가 컴파일 오류로 멈췄다
                        if (catalog.Has(t) && !catalog.Has(mt) && mt != t && (mt.Contains("<") || mt.Contains("[") || memberNumeric || mt == "bool" || mt == "string" || mt == "Vector3"
                            || catalog.EnumTypeNames.Contains(mt)))
                            return mv.ClassName + "." + value.RefMember + " 는 " + mt + " 형식이다. " + t + " 가 필요하다";
                        return null;
                    }
                    if (numeric || t == "bool" || t == "string" || t == "Vector3")
                    {
                        if (vars.TryGetValue(value.RefName, out var rv) && rv.Kind == "object") return "객체 변수를 넣을 수 없다";
                        return null;
                    }
                    if (value.RefMember == null && vars.TryGetValue(value.RefName, out var rv2) && rv2.Kind == "result" && rv2.ClassName != null
                        && catalog.Has(t) && !catalog.IsKindOf(rv2.ClassName, t))
                        return value.RefName + " 는 " + rv2.ClassName + " 를 돌려받은 결과라 " + t + " 자리에 넣을 수 없다";
                    if (value.RefMember == null && vars.TryGetValue(value.RefName, out var ov) && ov.Kind == "object" && ov.ClassName != null
                        && catalog.Has(t) && !catalog.IsKindOf(ov.ClassName, t))
                        return ov.ClassName + " 객체는 " + t + " 가 아니다";
                    // v68: 엔진 형식 자리(Transform 등)에 카탈로그 컴포넌트 객체를 그대로 넘긴 계획이 검증을 통과해 생성 파일 전체가 컴파일 오류로 멈췄다
                    if (value.RefMember == null && vars.TryGetValue(value.RefName, out var ev) && ev.Kind == "object" && ev.ClassName != null
                        && catalog.Has(ev.ClassName) && EngineValueTypes.Contains(t))
                    {
                        var same = catalog.Chain(ev.ClassName).SelectMany(k => k.Members)
                            .Where(x => x.MemberKind != "method" && x.IsPublic && FirstTypeWord(x.Signature) == t)
                            .Select(x => "{\"ref\":\"" + value.RefName + "\",\"member\":\"" + x.Name + "\"}").Distinct().ToList();
                        return ev.ClassName + " 객체는 " + t + " 가 아니다"
                            + (same.Count > 0 ? ". " + t + " 형식 멤버를 넣는다: " + string.Join(", ", same) : ". " + t + " 형식 값을 만들 수 없으면 이 호출을 쓰지 않는다");
                    }
                    return null;
                case ValueKind.Enum:
                    // 열거형 값은 같은 열거형 자리에만 넣는다(클래스, 숫자, 문자열 자리에 넣으면 실행 중 형 변환 오류)
                    if (t == value.EnumType || t.EndsWith("." + value.EnumType, StringComparison.Ordinal)) return null;
                    if (numeric || t == "bool" || t == "string" || t == "Vector3" || catalog.Has(t)) return value.EnumType + " 열거형 값을 넣을 수 없다";
                    // v68: 다른 열거형 자리(ProcessState 자리에 IngredientType 값)도 컴파일되지 않는다
                    if (catalog.EnumTypeNames.Any(e => t == e || t.EndsWith("." + e, StringComparison.Ordinal)))
                        return value.EnumType + " 열거형 값을 넣을 수 없다. " + t + " 값을 넣는다";
                    return null;
                default: return null;
            }
        }

        private static readonly HashSet<string> VectorParts = new HashSet<string> { "x", "y", "z", "magnitude" };

        /// <summary>
        /// v71: "필드" 또는 "필드.성분"(Vector3 의 x, y, z, magnitude)이 카탈로그의 주입 가능 필드이면 (형식, 실제 필드 이름, 성분)을 돌려준다.
        /// 주입 가능 필드는 setField 로 쓰는 비공개 필드라 같은 경로로 읽을 수 있다. 아니면 null 이고, 성분을 잘못 붙였으면 problem 에 사유를 둔다.
        /// </summary>
        private static Tuple<string, string, string> ResolveFieldRead(ApiCatalog catalog, string className, string member, out string problem)
        {
            problem = null;
            if (string.IsNullOrEmpty(member)) return null;
            var dot = member.IndexOf('.');
            var baseName = dot < 0 ? member : member.Substring(0, dot);
            var part = dot < 0 ? null : member.Substring(dot + 1);
            var f = catalog.FindInjectField(className, baseName);
            if (f == null || string.IsNullOrEmpty(f.Type)) return null;
            if (part != null && !(f.Type == "Vector3" && VectorParts.Contains(part)))
            {
                problem = className + "." + baseName + " 는 " + f.Type + " 형식이다. 성분은 Vector3 필드에만 x, y, z, magnitude 로 붙인다";
                return null;
            }
            // v72: 카탈로그는 같은 형식 필드를 "_walkSpeed/_runSpeed" 처럼 한 항목으로 묶는다. 묶음 이름을 그대로 읽어 MissingFieldException 이 났다
            var actual = string.IsNullOrEmpty(f.Field) || f.Field.Contains("/") ? baseName : f.Field;
            return Tuple.Create(f.Type, actual, part);
        }

        /// <summary>카탈로그 컴포넌트 객체를 그대로 넘기면 컴파일되지 않는 엔진 형식.</summary>
        private static readonly HashSet<string> EngineValueTypes = new HashSet<string> { "Transform", "GameObject", "Rigidbody", "Collider", "Renderer", "Camera", "Quaternion", "Vector2", "Color" };

        private static string FirstTypeWord(string signature) =>
            signature?.Split(new[] { ' ', '{' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(w => !Modifiers.Contains(w));

        private static readonly HashSet<string> Modifiers = new HashSet<string> { "public", "private", "protected", "internal", "static", "virtual", "override", "abstract", "sealed", "new", "extern", "async" };

        /// <summary>
        /// 카탈로그 시그니처로 반환형과 인자를 확인한다. 생성된 코드가 컴파일되지 않는 계획(void 결과 받기, 인자 수, 분명히 다른 형식)을 거른다.
        /// 시그니처를 읽지 못하면 아무것도 하지 않는다.
        /// </summary>
        private static void CheckSignature(CatalogMember m, PlanStep step, Dictionary<string, Var> vars, ApiCatalog catalog, string path, ValidationResult result)
        {
            if (m == null || m.MemberKind != "method" || string.IsNullOrEmpty(m.Signature)) return;
            var sig = m.Signature;
            var open = sig.IndexOf('(');
            var close = sig.LastIndexOf(')');
            if (open < 0 || close < open) return;

            var head = sig.Substring(0, open).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Where(w => !Modifiers.Contains(w)).ToList();
            if (head.Count < 2) return;
            var returnType = head[head.Count - 2];
            if (returnType == "void" && step.As != null)
                result.Add(path + ".as", step.Method + " 는 void 메서드라 결과를 받을 수 없다. as 를 뺀다");

            var inner = sig.Substring(open + 1, close - open - 1).Trim();
            var pars = inner.Length == 0 ? new List<string>() : inner.Split(',').Select(x => x.Trim()).ToList();
            if (pars.Any(x => x.Contains("<") || x.StartsWith("params ", StringComparison.Ordinal))) return;     // 제네릭, 가변 인자는 판단하지 않는다

            var required = pars.Count(x => !x.Contains("="));
            if (step.Args.Count > pars.Count)
                result.Add(path + ".args", step.Method + " 의 매개변수는 " + pars.Count + "개다(" + inner + ")");
            else if (step.Args.Count < required)
                result.Add(path + ".args", step.Method + " 에는 인자가 " + required + "개 이상 필요하다(" + inner + ")");

            for (var i = 0; i < step.Args.Count && i < pars.Count; i++)
            {
                var words = pars[i].Split('=')[0].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                if (words.Count < 2 || words[0] == "out" || words[0] == "ref" || words[0] == "in") continue;
                var problem = step.Args[i] != null ? TypeMismatch(words[0], step.Args[i], vars, catalog) : null;
                if (problem != null) result.Add(path + ".args[" + i + "]", "매개변수 " + words[1] + " 는 " + words[0] + " 형식이다. " + problem);
            }
        }

        private static PlanStep ValidateCall(Dictionary<string, object> obj, string path, ApiCatalog catalog,
            Dictionary<string, Var> vars, PlanStep step, ValidationResult result, Checker c)
        {
            if (c.Object(obj, path, new[] { "op", "method" }, new[] { "target", "args", "as", "static", "type" }) == null) return null;
            step.Method = c.String(obj, "method", path);
            step.Static = obj.TryGetValue("static", out var sv) && sv is bool sb && sb;

            string className;
            Var targetVar = null;
            if (step.Static)
            {
                step.Type = obj.ContainsKey("type") ? c.String(obj, "type", path) : null;
                if (step.Type == null) result.Add(path + ".type", "static 호출에는 type 이 필요하다");
                if (obj.ContainsKey("target")) result.Add(path + ".target", "static 호출에는 target 을 쓰지 않는다");
                className = step.Type;
                if (className != null && !catalog.Has(className)) result.Add(path + ".type", "카탈로그에 없는 클래스다: " + className);
            }
            else
            {
                step.Target = obj.ContainsKey("target") ? c.String(obj, "target", path) : null;
                if (step.Target == null) result.Add(path + ".target", "target 이 필요하다");
                var v = step.Target != null ? RequireObject(vars, step.Target, path + ".target", result) : null;
                className = v?.ClassName;
                targetVar = v;
            }

            if (className != null && catalog.Has(className) && step.Method != null)
            {
                var m = catalog.FindMember(className, step.Method);
                if (m == null || m.MemberKind != "method")
                    result.Add(path + ".method", className + " 에 그런 메서드가 카탈로그에 없다: " + step.Method);
                else if (!m.IsPublic)
                    result.Add(path + ".method", step.Method + " 는 공개 메서드가 아니다. invokePrivate 를 쓴다");
                else if (m.IsStatic != step.Static)
                    result.Add(path + ".method", step.Method + " 는 " + (m.IsStatic ? "static" : "인스턴스") + " 메서드다");

                if (m != null && m.MemberKind == "method") CheckNeedsSet(m, targetVar, step.Target, path, result);
                if (m != null && m.MemberKind == "method" && !step.Static) CheckAwoken(catalog, targetVar, step.Target, step.Method, path, result);
                if (targetVar != null) targetVar.CalledMethods.Add(step.Method);
            }

            ParseArgs(obj, path, vars, catalog, step, result, c);
            DefineResult(obj, step, vars, path, result, c);
            if (className != null && step.Method != null) CheckSignature(catalog.FindMember(className, step.Method), step, vars, catalog, path, result);
            if (className != null && step.Method != null) SetResultClass(catalog.FindMember(className, step.Method), step, vars, catalog);
            return step;
        }

        /// <summary>
        /// 카탈로그가 Awake 를 밝힌 컴포넌트(lifecycle 에 Awake)는 Awake 에서 내부 참조를 채운다. awake 없이 메서드를 부르면
        /// 그 참조가 null 이라 게임 코드에서 NullReferenceException 이 난다(v51 INT-007: PlayerInteraction._hands).
        /// </summary>
        private static void CheckAwoken(ApiCatalog catalog, Var target, string targetName, string method, string path, ValidationResult result)
        {
            if (target == null || target.ClassName == null) return;
            var lifecycle = catalog.LifecycleOf(target.ClassName);
            if (lifecycle == null || !lifecycle.Contains("Awake") || target.CalledMethods.Contains("Awake")) return;
            result.Add(path + ".method", target.ClassName + " 는 Awake 에서 내부 참조를 채운다. " + method + " 를 부르기 전에 {\"op\":\"awake\",\"target\":\"" + targetName + "\"} 를 둔다");
        }

        private static PlanStep ValidateInvokePrivate(Dictionary<string, object> obj, string path, ApiCatalog catalog,
            Dictionary<string, Var> vars, bool hasMeasure, PlanStep step, ValidationResult result, Checker c)
        {
            if (c.Object(obj, path, new[] { "op", "method" }, new[] { "target", "args", "as", "static", "type" }) == null) return null;
            step.Method = c.String(obj, "method", path);
            step.Static = obj.TryGetValue("static", out var sv) && sv is bool sb && sb;

            string className;
            Var targetVar = null;
            if (step.Static)
            {
                step.Type = obj.ContainsKey("type") ? c.String(obj, "type", path) : null;
                if (step.Type == null) result.Add(path + ".type", "static 호출에는 type 이 필요하다");
                if (obj.ContainsKey("target")) result.Add(path + ".target", "static 호출에는 target 을 쓰지 않는다");
                className = step.Type;
                if (className != null && !catalog.Has(className)) result.Add(path + ".type", "카탈로그에 없는 클래스다: " + className);
            }
            else
            {
                step.Target = obj.ContainsKey("target") ? c.String(obj, "target", path) : null;
                if (step.Target == null) result.Add(path + ".target", "target 이 필요하다");
                var v = step.Target != null ? RequireObject(vars, step.Target, path + ".target", result) : null;
                className = v?.ClassName;
                targetVar = v;
            }

            if (className != null && catalog.Has(className) && step.Method != null)
            {
                var m = catalog.FindMember(className, step.Method);
                if (m == null || m.MemberKind != "method")
                    result.Add(path + ".method", className + " 에 그런 메서드가 카탈로그에 없다: " + step.Method);
                else
                {
                    CheckNeedsSet(m, targetVar, step.Target, path, result);
                    if (!step.Static && step.Method != "Awake") CheckAwoken(catalog, targetVar, step.Target, step.Method, path, result);
                    if (targetVar != null) targetVar.CalledMethods.Add(step.Method);
                    if (m.IsPublic) result.Add(path + ".method", step.Method + " 는 공개 메서드다. call 을 쓴다");
                    if (m.IsStatic != step.Static) result.Add(path + ".method", step.Method + " 는 " + (m.IsStatic ? "static" : "인스턴스") + " 메서드다");
                    if (m.ReadsDeltaTime && !hasMeasure)
                        result.Add(path, step.Method + " 는 Time.deltaTime 을 읽는다. 호출 전에 measureDt 단계가 있어야 한다");
                }
            }

            ParseArgs(obj, path, vars, catalog, step, result, c);
            DefineResult(obj, step, vars, path, result, c);
            if (className != null && step.Method != null) CheckSignature(catalog.FindMember(className, step.Method), step, vars, catalog, path, result);
            if (className != null && step.Method != null) SetResultClass(catalog.FindMember(className, step.Method), step, vars, catalog);
            return step;
        }

        private static PlanStep ValidateExpect(Dictionary<string, object> obj, string path, ApiCatalog catalog,
            Dictionary<string, Var> vars, string corpus, PlanStep step, ValidationResult result, Checker c)
        {
            var isAssume = step.Op == "assume";
            var required = isAssume ? new[] { "op", "actual", "is" } : new[] { "op", "actual", "is", "evidence" };
            var optional = isAssume
                ? new[] { "expected", "expectedMinus", "tolerance", "why" }
                : new[] { "expected", "expectedMinus", "tolerance" };
            if (c.Object(obj, path, required, optional) == null) return null;

            var actual = c.Object(obj["actual"], path + ".actual", new[] { "target" }, new[] { "member" });
            if (actual != null)
            {
                step.ActualTarget = c.String(actual, "target", path + ".actual");
                step.ActualMember = actual.ContainsKey("member") ? c.String(actual, "member", path + ".actual") : null;
                if (step.ActualTarget != null)
                {
                    if (!vars.TryGetValue(step.ActualTarget, out var v))
                        result.Add(path + ".actual.target", "정의되지 않은 변수다: " + step.ActualTarget);
                    else if (step.ActualMember != null)
                    {
                        if (v.Kind != "object" || !catalog.Has(v.ClassName))
                            result.Add(path + ".actual.member", "이 변수에는 멤버를 읽을 수 없다(" + v.Kind + ")");
                        else
                        {
                            var m = catalog.FindMember(v.ClassName, step.ActualMember);
                            string fieldProblem = null;
                            var fieldRead = m == null ? ResolveFieldRead(catalog, v.ClassName, step.ActualMember, out fieldProblem) : null;
                            if (m == null && fieldRead != null)
                            {
                                // v71: 동작 뒤의 비공개 상태를 확인할 길이 없어 결과 변수를 지어내거나(정의 안 된 result) 약한 시험이 되던 문제
                                step.ActualFieldType = fieldRead.Item1; step.ActualFieldName = fieldRead.Item2; step.ActualPart = fieldRead.Item3;
                            }
                            else if (m == null && fieldProblem != null) result.Add(path + ".actual.member", fieldProblem);
                            else if (m == null) result.Add(path + ".actual.member", v.ClassName + " 에 그런 멤버가 카탈로그에 없다(공개 프로퍼티·필드나 주입 가능 필드만 읽을 수 있다): " + step.ActualMember);
                            else if (m.MemberKind == "method") result.Add(path + ".actual.member", "메서드는 읽을 수 없다. 프로퍼티·필드만 가능하다: " + step.ActualMember);
                            else if (!m.IsPublic) result.Add(path + ".actual.member", "공개 멤버가 아니라 읽을 수 없다: " + step.ActualMember);
                            else if (!isAssume) CheckNeedsState(m, v, vars, catalog, path, result);
                        }
                    }
                }
            }

            step.Is = c.String(obj, "is", path);
            if (step.Is != null && Array.IndexOf(Comparisons, step.Is) < 0)
                result.Add(path + ".is", "허용값이 아니다(" + string.Join(", ", Comparisons) + "): " + step.Is);

            var hasExpected = obj.ContainsKey("expected");
            var hasMinus = obj.ContainsKey("expectedMinus");
            if (step.Is != null && Array.IndexOf(NeedsExpected, step.Is) >= 0)
            {
                if (hasExpected == hasMinus)
                    result.Add(path, step.Is + " 에는 expected 와 expectedMinus 중 정확히 하나가 필요하다");
            }
            else if (step.Is != null && (hasExpected || hasMinus))
            {
                result.Add(path, step.Is + " 에는 expected 를 쓰지 않는다");
            }

            if (hasExpected) step.Expected = ParseValue(obj["expected"], path + ".expected", vars, catalog, result);

            if (hasMinus)
            {
                var mo = c.Object(obj["expectedMinus"], path + ".expectedMinus", new[] { "value", "dt" }, new string[0]);
                if (mo != null)
                {
                    step.ExpectedMinusValue = ParseValue(mo["value"], path + ".expectedMinus.value", vars, catalog, result);
                    step.ExpectedMinusDt = c.String(mo, "dt", path + ".expectedMinus");
                    if (step.ExpectedMinusDt != null && (!vars.TryGetValue(step.ExpectedMinusDt, out var dv) || dv.Kind != "dt"))
                        result.Add(path + ".expectedMinus.dt", "measureDt 로 만든 변수여야 한다: " + step.ExpectedMinusDt);
                }

                if (step.Is != "approx" && step.Is != "equal")
                    result.Add(path + ".expectedMinus", "equal 또는 approx 에서만 쓸 수 있다");
            }

            // 읽는 멤버의 형식과 기대값의 형식이 다르면 실행 중 항상 실패한다(예: bool 멤버에 숫자를 기대)
            if (step.ActualTarget != null && step.ActualMember != null && vars.TryGetValue(step.ActualTarget, out var av) && av.ClassName != null)
            {
                var am = catalog.FindMember(av.ClassName, step.ActualMember);
                var amt = am?.Signature?.Split(new[] { ' ', '{' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(w => !Modifiers.Contains(w));
                if (am == null && step.ActualFieldType != null) amt = step.ActualPart != null ? "float" : step.ActualFieldType;
                var numericExpected = hasMinus || (step.Expected != null && step.Expected.Kind == ValueKind.Number);
                if (amt == "bool" && numericExpected)
                    result.Add(path + ".expected", av.ClassName + "." + step.ActualMember + " 는 bool 이다. 숫자를 기대할 수 없다. is 를 true 또는 false 로 쓴다");
                else if (amt != null && NumericTypes.Contains(amt) && step.Expected != null && step.Expected.Kind == ValueKind.Bool)
                    result.Add(path + ".expected", av.ClassName + "." + step.ActualMember + " 는 " + amt + " 다. 참거짓을 기대할 수 없다");
                // 숫자 멤버에 문자열 기대값은 늘 다르다(v55 COOK-003: "{expr: 0.9 / 1.7}" 를 문자열로 씀)
                else if (amt != null && NumericTypes.Contains(amt) && step.Expected != null && step.Expected.Kind == ValueKind.String)
                    result.Add(path + ".expected", av.ClassName + "." + step.ActualMember + " 는 " + amt + " 다. 문자열을 기대할 수 없다. 숫자나 {\"expr\": \"식\"} 객체로 쓴다");
            }

            if (obj.TryGetValue("tolerance", out var tv))
            {
                if (step.Is != "approx") result.Add(path + ".tolerance", "approx 에서만 쓸 수 있다");
                if (tv is double t && t >= 0) step.Tolerance = t;
                else result.Add(path + ".tolerance", "0 이상의 숫자여야 한다");
            }

            if (isAssume)
            {
                // 준비 확인은 명세 인용이 필요 없다. 이유만 짧게 받는다.
                if (obj.ContainsKey("why")) step.Why = c.String(obj, "why", path, 3);
                return step;
            }

            step.Evidence = c.String(obj, "evidence", path, 3);
            if (step.Evidence != null && !SpecText.ContainsQuote(corpus, step.Evidence))
                result.Add(path + ".evidence", "명세 본문에 없는 문구다. 제공한 명세에서 글자 그대로 인용해야 한다: \"" + TcDesignValidator.Shorten(step.Evidence) + "\"");

            return step;
        }

        // ---------------------------------------------------------------- 공통

        private static Var RequireObject(Dictionary<string, Var> vars, string name, string path, ValidationResult result)
        {
            if (name == null) return null;
            if (!vars.TryGetValue(name, out var v))
            {
                result.Add(path, "정의되지 않은 변수다: " + name);
                return null;
            }

            if (v.Kind != "object" || v.ClassName == null)
            {
                result.Add(path, "객체 변수가 아니다(" + v.Kind + "): " + name);
                return null;
            }

            return v;
        }

        private static void ParseArgs(Dictionary<string, object> obj, string path, Dictionary<string, Var> vars,
            ApiCatalog catalog, PlanStep step, ValidationResult result, Checker c)
        {
            if (!obj.ContainsKey("args")) return;
            var args = c.Array(obj, "args", path, 0, 6);
            if (args == null) return;

            for (var i = 0; i < args.Count; i++)
            {
                var v = ParseValue(args[i], path + ".args[" + i + "]", vars, catalog, result);
                if (v != null) step.Args.Add(v);
            }
        }

        /// <summary>호출 결과 변수에 반환 형식(카탈로그 클래스일 때)을 기록한다. 그 변수를 인자로 넘길 때 형식을 검사하는 데 쓴다.</summary>
        private static void SetResultClass(CatalogMember m, PlanStep step, Dictionary<string, Var> vars, ApiCatalog catalog)
        {
            if (m == null || step.As == null || string.IsNullOrEmpty(m.Signature) || !vars.TryGetValue(step.As, out var v) || v.Kind != "result") return;
            var open = m.Signature.IndexOf('(');
            if (open < 0) return;
            var rt = m.Signature.Substring(0, open).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Where(w => !Modifiers.Contains(w)).Reverse().Skip(1).FirstOrDefault();
            if (rt != null && catalog.Has(rt)) v.ClassName = rt;
        }

        private static void DefineResult(Dictionary<string, object> obj, PlanStep step, Dictionary<string, Var> vars,
            string path, ValidationResult result, Checker c)
        {
            if (!obj.ContainsKey("as")) return;
            step.As = c.String(obj, "as", path);
            Define(vars, step.As, new Var { Kind = "result" }, path + ".as", result);
        }

        private static void Define(Dictionary<string, Var> vars, string name, Var v, string path, ValidationResult result)
        {
            if (name == null) return;
            if (!IdentRe.IsMatch(name))
            {
                result.Add(path, "변수 이름 형식이 아니다(소문자로 시작, 영문·숫자 31자 이하): " + name);
                return;
            }

            if (Reserved.Contains(name))
            {
                result.Add(path, "C# 예약어는 변수 이름으로 쓸 수 없다: " + name);
                return;
            }

            if (vars.ContainsKey(name))
            {
                result.Add(path, "같은 이름의 변수가 이미 있다: " + name);
                return;
            }

            vars[name] = v;
        }

        private static PlanValue ParseValue(object value, string path, Dictionary<string, Var> vars, ApiCatalog catalog,
            ValidationResult result)
        {
            if (value is double d) return new PlanValue { Kind = ValueKind.Number, Number = d };
            if (value is bool b) return new PlanValue { Kind = ValueKind.Bool, Bool = b };
            if (value is string s) return new PlanValue { Kind = ValueKind.String, Text = s };

            var o = value as Dictionary<string, object>;
            if (o == null)
            {
                result.Add(path, "값은 숫자, 문자열, 불리언 또는 {ref}/{vec3}/{enum,name}/{nameof} 객체여야 한다(" + JsonRead.TypeName(value) + ")");
                return null;
            }

            var c = new Checker(result);
            if (o.ContainsKey("ref"))
            {
                if (c.Object(o, path, new[] { "ref" }, new[] { "member" }) == null) return null;
                var name = c.String(o, "ref", path);
                var pv = new PlanValue { Kind = ValueKind.Ref, RefName = name };
                if (o.ContainsKey("member"))
                {
                    pv.RefMember = c.String(o, "member", path);
                    if (pv.RefMember != null && !MemberRe.IsMatch(pv.RefMember)) result.Add(path + ".member", "멤버 이름 형식이 아니다");
                }

                if (name != null)
                {
                    if (!vars.TryGetValue(name, out var v)) result.Add(path + ".ref", "정의되지 않은 변수다: " + name);
                    else if (pv.RefMember != null)
                    {
                        if (v.Kind != "object" || !catalog.Has(v.ClassName)) result.Add(path + ".member", "이 변수에는 멤버를 읽을 수 없다(" + v.Kind + ")");
                        else
                        {
                            var m = catalog.FindMember(v.ClassName, pv.RefMember);
                            if (m == null || m.MemberKind == "method" || !m.IsPublic)
                                result.Add(path + ".member", v.ClassName + " 의 공개 프로퍼티·필드 목록에 없다: " + pv.RefMember);
                        }
                    }
                }

                return pv;
            }

            if (o.ContainsKey("expr"))
            {
                // 사칙연산 식. 작은 모델은 소수 계산을 자주 틀리므로 식으로 받고 값은 여기서 계산한다(렌더링은 계산한 숫자).
                if (c.Object(o, path, new[] { "expr" }, new string[0]) == null) return null;
                var ex = c.String(o, "expr", path);
                if (ex == null) return null;
                if (ex.Length > 80 || !System.Text.RegularExpressions.Regex.IsMatch(ex, @"^[0-9.+\-*/() ]+$") || !ex.Any(char.IsDigit))
                {
                    result.Add(path + ".expr", "숫자와 + - * / ( ) 만 쓴 식이어야 한다: " + ex);
                    return null;
                }
                if (!Arith.TryEval(ex, out var val) || double.IsNaN(val) || double.IsInfinity(val))
                {
                    result.Add(path + ".expr", "계산할 수 없는 식이다: " + ex);
                    return null;
                }
                return new PlanValue { Kind = ValueKind.Number, Number = val, Text = ex };
            }

            if (o.ContainsKey("vec3"))
            {
                if (c.Object(o, path, new[] { "vec3" }, new string[0]) == null) return null;
                var list = o["vec3"] as List<object>;
                if (list == null || list.Count != 3 || !list.All(x => x is double))
                {
                    result.Add(path + ".vec3", "숫자 3개의 배열이어야 한다");
                    return null;
                }

                return new PlanValue { Kind = ValueKind.Vec3, Vec = list.Cast<double>().ToArray() };
            }

            if (o.ContainsKey("enum"))
            {
                if (c.Object(o, path, new[] { "enum", "name" }, new string[0]) == null) return null;
                var et = c.String(o, "enum", path);
                var en = c.String(o, "name", path);
                if (et != null && !MemberRe.IsMatch(et)) result.Add(path + ".enum", "형식 이름이 아니다");
                if (en != null && !MemberRe.IsMatch(en)) result.Add(path + ".name", "열거형 값 이름이 아니다");
                if (et != null && en != null)
                {
                    var values = catalog.EnumValues(et);
                    if (values != null && !values.Contains(en))
                        result.Add(path + ".name", et + " 에 " + en + " 값이 없다. 가능한 값: " + string.Join(", ", values.OrderBy(x => x, StringComparer.Ordinal)));
                }
                return new PlanValue { Kind = ValueKind.Enum, EnumType = et, EnumName = en };
            }

            if (o.ContainsKey("nameof"))
            {
                if (c.Object(o, path, new[] { "nameof" }, new string[0]) == null) return null;
                var t = c.String(o, "nameof", path);
                if (t != null && !MemberRe.IsMatch(t)) result.Add(path + ".nameof", "이름 형식이 아니다");
                return new PlanValue { Kind = ValueKind.NameOf, Text = t };
            }

            if (o.ContainsKey("expectedMinus") && path.EndsWith(".expected", StringComparison.Ordinal))
            {
                result.Add(path, "expected 안에 expectedMinus 를 넣을 수 없다. expectedMinus 는 expected 와 같은 층의 키이고 이때 expected 는 쓰지 않는다. "
                    + "모양: {\"op\":\"expect\",\"actual\":{...},\"is\":\"approx\",\"expectedMinus\":{\"value\":시작값,\"dt\":\"dt변수\"},\"tolerance\":수,\"evidence\":\"...\"}");
                return null;
            }

            result.Add(path, "알 수 없는 값 객체다(받은 키: " + string.Join(", ", o.Keys) + "). {ref}, {vec3}, {enum,name}, {nameof} 중 하나여야 한다");
            return null;
        }
    }
    /// <summary>숫자와 + - * / ( ) 로 된 식을 계산한다. 실패하면 false.</summary>
    public static class Arith
    {
        public static bool TryEval(string text, out double value)
        {
            value = 0;
            var pos = 0;
            try
            {
                value = Expr(text, ref pos);
                Skip(text, ref pos);
                return pos == text.Length;
            }
            catch (FormatException) { return false; }
        }

        private static void Skip(string s, ref int p) { while (p < s.Length && s[p] == ' ') p++; }

        private static double Expr(string s, ref int p)
        {
            var v = Term(s, ref p);
            for (Skip(s, ref p); p < s.Length && (s[p] == '+' || s[p] == '-'); Skip(s, ref p))
            {
                var op = s[p++];
                var r = Term(s, ref p);
                v = op == '+' ? v + r : v - r;
            }
            return v;
        }

        private static double Term(string s, ref int p)
        {
            var v = Factor(s, ref p);
            for (Skip(s, ref p); p < s.Length && (s[p] == '*' || s[p] == '/'); Skip(s, ref p))
            {
                var op = s[p++];
                var r = Factor(s, ref p);
                v = op == '*' ? v * r : v / r;
            }
            return v;
        }

        private static double Factor(string s, ref int p)
        {
            Skip(s, ref p);
            if (p >= s.Length) throw new FormatException();
            if (s[p] == '-') { p++; return -Factor(s, ref p); }
            if (s[p] == '(')
            {
                p++;
                var v = Expr(s, ref p);
                Skip(s, ref p);
                if (p >= s.Length || s[p] != ')') throw new FormatException();
                p++;
                return v;
            }
            var start = p;
            while (p < s.Length && (char.IsDigit(s[p]) || s[p] == '.')) p++;
            if (start == p) throw new FormatException();
            if (!double.TryParse(s.Substring(start, p - start), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n))
                throw new FormatException();
            return n;
        }
    }
}
