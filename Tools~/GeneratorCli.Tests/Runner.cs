using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

// Unity Test Runner 대신 쓰는 최소 실행기: Unity가 제공하는 nunit.framework.dll 을 참조해
// [Test]/[TestCase]/[SetUp] 을 리플렉션으로 찾아 실행한다. Unity 가 없는 환경에서 Core 로직만 검증하기 위한 것이다.
public static class Runner
{
    static string Attr(MemberInfo m, string attrName, int ctorIndex = 0)
    {
        foreach (var d in m.GetCustomAttributesData())
            if (d.AttributeType.Name == attrName && d.ConstructorArguments.Count > ctorIndex)
                return d.ConstructorArguments[ctorIndex].Value?.ToString();
        return null;
    }

    // 파생 속성(RequirementAttribute : CategoryAttribute 등)도 부모 이름으로 찾는다.
    static bool IsA(Type t, string name)
    {
        for (; t != null; t = t.BaseType) if (t.Name == name) return true;
        return false;
    }

    static string TcId(MethodInfo m)
    {
        foreach (var d in m.GetCustomAttributesData())
        {
            if (d.AttributeType.Name == "TcAttribute" && d.ConstructorArguments.Count == 1)
                return d.ConstructorArguments[0].Value?.ToString();
            if (IsA(d.AttributeType, "PropertyAttribute") && d.ConstructorArguments.Count == 2 &&
                (string)d.ConstructorArguments[0].Value == "TC")
                return d.ConstructorArguments[1].Value?.ToString();
        }
        return "";
    }

    static List<string> Categories(MethodInfo m)
    {
        var l = new List<string>();
        foreach (var d in m.GetCustomAttributesData())
            if (IsA(d.AttributeType, "CategoryAttribute") && d.ConstructorArguments.Count > 0)
                l.Add(d.ConstructorArguments[0].Value.ToString());
        return l;
    }

    static string J(string s) => "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "\\n") + "\"";

    public static int Main(string[] args)
    {
        var asm = Assembly.GetExecutingAssembly();
        var rows = new List<string>();
        int pass = 0, fail = 0;
        var failures = new List<string>();

        foreach (var type in asm.GetTypes().Where(t => t.GetCustomAttributesData().Any(d => d.AttributeType.Name == "TestFixtureAttribute")).OrderBy(t => t.Name))
        {
            var setup = type.GetMethods().FirstOrDefault(m => m.GetCustomAttributesData().Any(d => d.AttributeType.Name == "SetUpAttribute"));
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                var cases = new List<object[]>();
                bool isTest = false;
                foreach (var d in m.GetCustomAttributesData())
                {
                    if (d.AttributeType.Name == "TestAttribute") { isTest = true; if (m.GetParameters().Length == 0) cases.Add(new object[0]); }
                    if (d.AttributeType.Name == "TestCaseAttribute")
                    {
                        isTest = true;
                        var list = new List<object>();
                        Action<object> add = null;
                        add = v =>
                        {
                            if (v is CustomAttributeTypedArgument t) { add(t.Value); return; }
                            list.Add(v);
                        };
                        foreach (var ca in d.ConstructorArguments)
                        {
                            if (ca.Value is System.Collections.IEnumerable en && !(ca.Value is string))
                                foreach (var x in en) add(x);
                            else add(ca.Value);
                        }
                        var ps = m.GetParameters();
                        for (int i = 0; i < list.Count && i < ps.Length; i++)
                            list[i] = Convert.ChangeType(list[i], ps[i].ParameterType);
                        cases.Add(list.ToArray());
                    }
                }
                if (!isTest) continue;

                foreach (var c in cases)
                {
                    var inst = Activator.CreateInstance(type);
                    string status = "Pass", msg = "";
                    try
                    {
                        setup?.Invoke(inst, null);
                        m.Invoke(inst, c);
                        pass++;
                    }
                    catch (TargetInvocationException tie)
                    {
                        status = "Fail"; fail++;
                        msg = tie.InnerException?.GetType().Name + ": " + tie.InnerException?.Message + (Environment.GetEnvironmentVariable("TRACE") == "1" ? "\n" + tie.InnerException?.StackTrace : "");
                        failures.Add(TcId(m) + " " + m.Name + (c.Length > 0 ? "(" + string.Join(",", c) + ")" : "") + "\n      " + msg.Replace("\n", "\n      "));
                    }
                    var name = m.Name + (c.Length > 0 ? "(" + string.Join(",", c.Select(x => Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture))) + ")" : "");
                    rows.Add("{\"tc\":" + J(TcId(m)) + ",\"fixture\":" + J(type.Name) + ",\"name\":" + J(name) + ",\"categories\":[" + string.Join(",", Categories(m).Select(J)) + "],\"status\":" + J(status) + ",\"message\":" + J(msg) + "}");
                }
            }
        }

        File.WriteAllText(args.Length > 0 ? args[0] : "results.json", "[\n" + string.Join(",\n", rows) + "\n]", new UTF8Encoding(false));
        Console.WriteLine($"실행 {pass + fail}건: 통과 {pass}, 실패 {fail}");
        foreach (var f in failures) Console.WriteLine("  FAIL " + f);
        return fail == 0 ? 0 : 1;
    }
}
