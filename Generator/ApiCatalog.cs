using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Testing.Shared.Generator
{
    public sealed class CatalogMember
    {
        public string Name;
        public List<string> Names = new List<string>();
        public string MemberKind;      // method | property | field
        public string Signature;
        public string Visibility;      // public | private | protected (static 은 IsStatic)
        public bool IsStatic;
        public bool ReadsDeltaTime;

        /// <summary>
        /// 이 메서드가 읽는 주입 필드. 호출 전에 setField 로 값을 넣지 않으면 기본값을 읽는다.
        /// </summary>
        public List<string> NeedsSet = new List<string>();

        /// <summary>
        /// 이 멤버를 읽기 전에 만들어 둬야 하는 상태(사전조건). 각 항목은 그 상태를 만드는 호출이나 필드 주입 후보를 가진다.
        /// 후보 중 하나도 같은 오브젝트에서 일어나지 않은 채 expect 하면 검증기가 거부한다.
        /// </summary>
        public List<StateNeed> NeedsState = new List<StateNeed>();
        public bool UsesPhysicsQuery;
        public string Note;

        public bool IsPublic => Visibility != null && Visibility.StartsWith("public", StringComparison.Ordinal);
    }

    public sealed class StateNeed
    {
        public string Describe;                              // 필요한 상태를 말로 설명
        public List<StateVia> Via = new List<StateVia>();    // 이 상태를 만드는 방법(하나만 해도 충족)
    }

    public sealed class StateVia
    {
        public string Type;    // 같은 오브젝트에 붙은 클래스 이름
        public string Method;  // 호출해야 하는 메서드 (Method 또는 Field 중 하나)
        public string Field;   // setField 로 넣어야 하는 필드

        public string Label => Type + "." + (Method ?? Field) + (Method != null ? " 호출" : " 주입");
    }

    public sealed class CatalogField
    {
        public string Field;
        public List<string> Names = new List<string>();
        public string Type;
        public string Note;
    }

    public sealed class CatalogClass
    {
        public string Name;
        public string Namespace;
        public string Kind;            // component | scriptable | abstract | interface
        public string BaseClass;
        public string Create;
        public List<CatalogMember> Members = new List<CatalogMember>();
        public List<CatalogField> Inject = new List<CatalogField>();
        public List<string> Risks = new List<string>();

        /// <summary>
        /// 만들면 자동으로 같이 붙는 컴포넌트(RequireComponent). 없으면 빈 목록.
        /// </summary>
        public List<string> Requires = new List<string>();

        /// <summary>
        /// 클래스가 정의한 수명주기 메서드(Awake, OnEnable 등). null 이면 카탈로그가 알려 주지 않는 것이고,
        /// 빈 목록이면 '없다'고 밝힌 것이다.
        /// </summary>
        public List<string> Lifecycle;

        /// <summary>
        /// 수명주기(Awake 등)가 실행될 때 같은 오브젝트에 있어야 하는 형식(클래스나 인터페이스 이름).
        /// 없으면 빈 목록. 이것이 빠진 채 awake 하면 게임 코드가 오류 로그를 남기거나 예외를 던진다.
        /// </summary>
        public List<string> Needs = new List<string>();

        /// <summary>이 클래스가 구현하는 인터페이스 이름. needs 를 채울 수 있는 구현을 찾는 데 쓴다.</summary>
        public List<string> Implements = new List<string>();
        public List<string> Companions = new List<string>(); // 이 클래스를 시험할 때 함께 만들어야 하는 보조 클래스

        /// <summary>시험 코드에서 직접 만들 수 있는 종류인가.</summary>
        public bool IsCreatable => Kind == "component" || Kind == "scriptable";
    }

    /// <summary>
    /// 게임 코드의 호출 가능 목록(api_catalog.json).
    /// LLM 에게는 이 목록만 알려 주고, 검증기는 여기에 없는 이름을 쓴 계획을 거부한다.
    /// </summary>
    public sealed class ApiCatalog
    {
        private readonly Dictionary<string, CatalogClass> _classes = new Dictionary<string, CatalogClass>();
        private readonly Dictionary<string, string> _enumNamespaces = new Dictionary<string, string>();
        private readonly Dictionary<string, List<string>> _enumValues = new Dictionary<string, List<string>>();

        /// <summary>
        /// 열거형이 가진 값 이름 집합. 카탈로그가 값 목록(values)을 밝히지 않았으면 null(알 수 없음 — 막지 않는다).
        /// </summary>
        public IReadOnlyCollection<string> EnumValues(string enumName) =>
            enumName != null && _enumValues.TryGetValue(enumName, out var set) ? set : null;

        /// <summary>열거형 이름의 네임스페이스. 카탈로그 enums 에 없으면 null.</summary>
        public string EnumNamespace(string enumName) => enumName != null && _enumNamespaces.TryGetValue(enumName, out var ns) ? ns : null;

        public IEnumerable<CatalogClass> Classes => _classes.Values;

        /// <summary>
        /// 만든 뒤 반드시 불러야 하는 초기화 메서드. 카탈로그 create 설명에 '메서드(...)' 로 적힌 이 클래스의 인스턴스 메서드다
        /// (예: IngredientItem 의 "IngredientItem 을 만들고 Initialize(정의)를 호출한다").
        /// </summary>
        public IReadOnlyList<string> InitMethodsOf(string className)
        {
            var c = Get(className);
            var list = new List<string>();
            if (c == null || string.IsNullOrEmpty(c.Create)) return list;
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(c.Create, @"([A-Z][A-Za-z0-9]*)\s*\("))
            {
                var member = c.Members.FirstOrDefault(x => x.MemberKind == "method" && !x.IsStatic && x.Names.Contains(m.Groups[1].Value));
                if (member != null && !list.Contains(member.Name)) list.Add(member.Name);
            }
            return list;
        }

        /// <summary>카탈로그가 아는 열거형 이름 전부.</summary>
        public IEnumerable<string> EnumTypeNames => _enumNamespaces.Keys.Union(_enumValues.Keys);

        public static ApiCatalog FromJson(object parsed)
        {
            var root = parsed as Dictionary<string, object>;
            if (root == null || !(root.TryGetValue("classes", out var list)) || !(list is List<object> classes))
                throw new ArgumentException("카탈로그 JSON 에 classes 배열이 없다");

            var catalog = new ApiCatalog();
            foreach (var item in classes)
            {
                var o = (Dictionary<string, object>)item;
                var c = new CatalogClass
                {
                    Name = Str(o, "class"),
                    Namespace = Str(o, "namespace"),
                    Kind = Str(o, "kind") ?? "component",
                    BaseClass = Str(o, "baseClass"),
                    Create = Str(o, "create"),
                };

                if (o.TryGetValue("members", out var ms) && ms is List<object> memberList)
                {
                    foreach (var mo in memberList.Cast<Dictionary<string, object>>())
                    {
                        var sig = Str(mo, "signature") ?? "";
                        var vis = Str(mo, "visibility") ?? "public";
                        var member = new CatalogMember
                        {
                            Name = Str(mo, "name"),
                            MemberKind = Str(mo, "memberKind") ?? "method",
                            Signature = sig,
                            Visibility = vis,
                            IsStatic = vis.Contains("static") || sig.StartsWith("static", StringComparison.Ordinal),
                            ReadsDeltaTime = Bool(mo, "readsTimeDeltaTime"),
                            UsesPhysicsQuery = Bool(mo, "usesPhysicsQuery"),
                            Note = Str(mo, "note"),
                        };
                        member.Names.AddRange(Names(mo, member.Name));
                        if (mo.TryGetValue("needsSet", out var ns) && ns is List<object> needsSetList)
                            member.NeedsSet.AddRange(needsSetList.OfType<string>());
                        if (mo.TryGetValue("needsState", out var nst) && nst is List<object> needsStateList)
                        {
                            foreach (var stateItem in needsStateList.OfType<Dictionary<string, object>>())
                            {
                                var need = new StateNeed { Describe = Str(stateItem, "describe") };
                                if (stateItem.TryGetValue("via", out var viaObj) && viaObj is List<object> viaList)
                                    foreach (var vo in viaList.OfType<Dictionary<string, object>>())
                                        need.Via.Add(new StateVia { Type = Str(vo, "type"), Method = Str(vo, "method"), Field = Str(vo, "field") });
                                if (need.Via.Count > 0) member.NeedsState.Add(need);
                            }
                        }
                        c.Members.Add(member);
                    }
                }

                if (o.TryGetValue("inject", out var inj) && inj is List<object> injectList)
                {
                    foreach (var io in injectList.Cast<Dictionary<string, object>>())
                    {
                        var field = new CatalogField { Field = Str(io, "field"), Type = Str(io, "type"), Note = Str(io, "note") };
                        field.Names.AddRange(Names(io, field.Field));
                        c.Inject.Add(field);
                    }
                }

                if (o.TryGetValue("requires", out var rq) && rq is List<object> requireList)
                    c.Requires.AddRange(requireList.OfType<string>());

                if (o.TryGetValue("lifecycle", out var lc) && lc is List<object> lifecycleList)
                    c.Lifecycle = lifecycleList.OfType<string>().ToList();

                if (o.TryGetValue("needs", out var nd) && nd is List<object> needList)
                    c.Needs.AddRange(needList.OfType<string>());

                if (o.TryGetValue("implements", out var im) && im is List<object> implList)
                    c.Implements.AddRange(implList.OfType<string>());

                if (o.TryGetValue("companions", out var cp) && cp is List<object> companionList)
                    c.Companions.AddRange(companionList.OfType<string>());

                if (o.TryGetValue("risks", out var rk) && rk is List<object> riskList)
                    c.Risks.AddRange(riskList.OfType<string>());

                catalog._classes[c.Name] = c;
            }

            if (root.TryGetValue("enums", out var en) && en is List<object> enumList)
            {
                foreach (var eo in enumList.OfType<Dictionary<string, object>>())
                {
                    var name = Str(eo, "name");
                    var ns = Str(eo, "namespace");
                    if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(ns)) catalog._enumNamespaces[name] = ns;
                    if (!string.IsNullOrEmpty(name) && eo.TryGetValue("values", out var ev) && ev is List<object> valueList)
                        catalog._enumValues[name] = valueList.OfType<string>().ToList();
                }
            }

            return catalog;
        }

        public bool Has(string className) => className != null && _classes.ContainsKey(className);

        public CatalogClass Get(string className)
        {
            return className != null && _classes.TryGetValue(className, out var c) ? c : null;
        }

        /// <summary>클래스와 그 기본 클래스 사슬을 위에서 아래로(자기 자신 먼저) 돌려준다.</summary>
        public IEnumerable<CatalogClass> Chain(string className)
        {
            var seen = new HashSet<string>();
            var current = Get(className);
            while (current != null && seen.Add(current.Name))
            {
                yield return current;
                current = Get(current.BaseClass);
            }
        }

        public CatalogMember FindMember(string className, string name)
        {
            foreach (var c in Chain(className))
                foreach (var m in c.Members)
                    if (m.Names.Contains(name)) return m;
            return null;
        }

        /// <summary>
        /// 클래스 사슬이 밝힌 수명주기 메서드 합집합. 사슬의 어느 클래스도 lifecycle 을 밝히지 않았으면 null(알 수 없음).
        /// </summary>
        public IReadOnlyCollection<string> LifecycleOf(string className)
        {
            HashSet<string> set = null;
            foreach (var c in Chain(className))
            {
                if (c.Lifecycle == null) continue;
                if (set == null) set = new HashSet<string>();
                foreach (var m in c.Lifecycle) set.Add(m);
            }

            return set;
        }

        /// <summary>
        /// 클래스 하나가 오브젝트에 있을 때 함께 있다고 볼 수 있는 형식 이름 집합:
        /// 자기 자신, 기본 클래스 사슬, 구현하는 인터페이스, RequireComponent 로 자동 부착되는 클래스(재귀).
        /// </summary>
        /// <summary>className 이 typeName 이거나 그 하위 클래스, 구현체인지 본다(RequireComponent 로 붙는 짝은 포함하지 않는다).</summary>
        public bool IsKindOf(string className, string typeName)
        {
            foreach (var c in Chain(className))
            {
                if (c.Name == typeName || c.Implements.Contains(typeName)) return true;
            }

            return false;
        }

        public void CollectProvided(string className, HashSet<string> into)
        {
            foreach (var c in Chain(className))
            {
                if (!into.Add(c.Name))
                    continue;
                foreach (var i in c.Implements) into.Add(i);
                foreach (var r in c.Requires) CollectProvided(r, into);
            }

            // 카탈로그에 없는 이름(예: 엔진 클래스)도 이름 그대로는 있다고 본다.
            into.Add(className);
        }

        /// <summary>
        /// 이 클래스를 시험할 때 함께 만들어야 하는 보조 클래스(companions)를 되돌린다. 카탈로그에 적힌 것만 쓴다.
        /// 보조 클래스가 또 다른 보조 클래스를 요구하면 그것도 따라간다.
        /// </summary>
        public IReadOnlyList<string> CompanionsOf(string className)
        {
            var result = new List<string>();
            var queue = new Queue<string>();
            queue.Enqueue(className);
            while (queue.Count > 0)
            {
                var name = queue.Dequeue();
                if (!_classes.TryGetValue(name, out var c)) continue;
                foreach (var x in c.Companions)
                    if (x != className && !result.Contains(x)) { result.Add(x); queue.Enqueue(x); }
            }
            return result;
        }

        /// <summary>클래스 사슬이 밝힌 needs 의 합집합.</summary>
        public IReadOnlyCollection<string> NeedsOf(string className)
        {
            var set = new List<string>();
            foreach (var c in Chain(className))
                foreach (var n in c.Needs)
                    if (!set.Contains(n)) set.Add(n);
            return set;
        }

        public CatalogField FindInjectField(string className, string name)
        {
            foreach (var c in Chain(className))
                foreach (var f in c.Inject)
                    if (f.Names.Contains(name)) return f;
            return null;
        }

        /// <summary>프롬프트에 넣을 목록. 지정한 클래스와 그 기본 클래스만 담는다.</summary>
        public string ToPromptText(IEnumerable<string> classNames)
        {
            var sb = new StringBuilder();
            var written = new HashSet<string>();
            foreach (var name in classNames)
            {
                foreach (var c in Chain(name))
                {
                    if (!written.Add(c.Name)) continue;
                    sb.Append("## ").Append(c.Name).Append(" (").Append(c.Kind).Append(", 네임스페이스 ").Append(c.Namespace);
                    if (!string.IsNullOrEmpty(c.BaseClass) && Has(c.BaseClass)) sb.Append(", 기본 클래스 ").Append(c.BaseClass);
                    sb.Append(")\n");
                    if (!string.IsNullOrEmpty(c.Create)) sb.Append("생성: ").Append(c.Create).Append('\n');
                    if (c.Requires.Count > 0)
                        sb.Append("함께 붙는 컴포넌트(RequireComponent): ").Append(string.Join(", ", c.Requires)).Append('\n');
                    if (c.Implements.Count > 0)
                        sb.Append("구현하는 인터페이스: ").Append(string.Join(", ", c.Implements)).Append('\n');
                    if (c.Needs.Count > 0)
                        sb.Append("awake 전에 같은 오브젝트에 있어야 하는 형식(needs): ").Append(string.Join(", ", c.Needs))
                          .Append(" — 이것을 구현한 클래스를 create 의 on 으로 먼저 붙이지 않고 awake 하면 게임 코드가 오류를 낸다\n");
                    if (c.Lifecycle != null && c.Lifecycle.Count > 0)
                        sb.Append("수명주기: ").Append(string.Join(", ", c.Lifecycle))
                          .Append(" — EditMode 에서는 자동으로 불리지 않는다. 필요한 컴포넌트를 create 의 on 으로 같은 오브젝트에 붙인 뒤 awake 단계로 실행한다\n");

                    foreach (var f in c.Inject)
                    {
                        sb.Append("주입 가능 필드(setField 로 넣고 expect 로 읽음): ").Append(string.Join(", ", f.Names)).Append(" : ").Append(f.Type);
                        if (!string.IsNullOrEmpty(f.Note)) sb.Append(" — ").Append(f.Note);
                        sb.Append('\n');
                    }

                    foreach (var m in c.Members)
                    {
                        sb.Append("- [").Append(m.MemberKind).Append(", ").Append(m.Visibility).Append(m.IsStatic && !m.Visibility.Contains("static") ? " static" : "").Append("] ")
                          .Append(string.Join("/", m.Names));
                        if (m.MemberKind == "method") sb.Append("  ").Append(m.Signature);
                        else if (m.Signature != string.Join("/", m.Names)) sb.Append("  ").Append(m.Signature);
                        if (m.ReadsDeltaTime) sb.Append("  (Time.deltaTime 을 읽음: 호출 전에 measureDt)");
                        if (m.NeedsSet.Count > 0) sb.Append("  (호출 전에 setField 로 ").Append(string.Join(", ", m.NeedsSet)).Append(" 를 넣어야 함)");
                        foreach (var need in m.NeedsState)
                            sb.Append("  (읽기 전에 필요: ").Append(need.Describe).Append(" — ")
                              .Append(string.Join(" 또는 ", need.Via.Select(x => x.Label))).Append(")");
                        if (!string.IsNullOrEmpty(m.Note)) sb.Append(" — ").Append(m.Note);
                        sb.Append('\n');
                    }

                    sb.Append('\n');
                }
            }

            if (_enumValues.Count > 0)
            {
                sb.Append("## 열거형 값(이 이름만 쓴다)\n");
                foreach (var kv in _enumValues.OrderBy(k => k.Key, StringComparer.Ordinal))
                    sb.Append(kv.Key).Append(": ").Append(string.Join(", ", kv.Value)).Append('\n');
            }

            return sb.ToString();
        }

        private static string Str(Dictionary<string, object> o, string key)
        {
            return o.TryGetValue(key, out var v) ? v as string : null;
        }

        private static bool Bool(Dictionary<string, object> o, string key)
        {
            return o.TryGetValue(key, out var v) && v is bool b && b;
        }

        private static IEnumerable<string> Names(Dictionary<string, object> o, string fallback)
        {
            if (o.TryGetValue("names", out var v) && v is List<object> list && list.Count > 0)
                return list.OfType<string>().ToList();
            return new[] { fallback };
        }
    }

    /// <summary>명세 본문에서 근거 문구를 찾는 도구.</summary>
    public static class SpecText
    {
        /// <summary>마크다운 강조와 공백 차이를 무시하고 비교하도록 정리한다.</summary>
        public static string Normalize(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";

            var sb = new StringBuilder(text.Length);
            var lastWasSpace = false;
            foreach (var c in text)
            {
                if (c == '*' || c == '`' || c == '|') continue; // 강조, 코드, 표 구분선
                if (char.IsWhiteSpace(c))
                {
                    if (!lastWasSpace && sb.Length > 0) sb.Append(' ');
                    lastWasSpace = true;
                    continue;
                }

                sb.Append(c);
                lastWasSpace = false;
            }

            return sb.ToString().Trim();
        }

        public static bool ContainsQuote(string normalizedCorpus, string quote)
        {
            var q = Normalize(quote);
            return q.Length > 0 && normalizedCorpus.Contains(q);
        }
    }
}
