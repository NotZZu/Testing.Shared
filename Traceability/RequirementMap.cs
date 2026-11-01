using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

namespace Testing.Shared.Traceability
{
    /// <summary>요구사항 하나와 그것을 검증하는 테스트 메서드 하나의 연결.</summary>
    public sealed class TestTrace
    {
        public string RequirementId { get; }
        public string TcId { get; }
        public string Fixture { get; }
        public string Method { get; }

        public TestTrace(string requirementId, string tcId, string fixture, string method)
        {
            RequirementId = requirementId;
            TcId = tcId;
            Fixture = fixture;
            Method = method;
        }
    }

    /// <summary>
    /// 어셈블리의 테스트 메서드를 훑어 요구사항 ID ↔ 테스트 연결표를 만든다 (리플렉션만 사용).
    /// Sprint 3 의 Report 모듈이 이 표와 요구사항 문서를 대조해 커버리지를 계산한다.
    /// </summary>
    public static class RequirementMap
    {
        public static IReadOnlyList<TestTrace> Scan(Assembly assembly)
        {
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));
            var result = new List<TestTrace>();

            foreach (var type in SafeTypes(assembly))
            {
                var classRequirements = type.GetCustomAttributes(typeof(RequirementAttribute), true)
                    .Cast<RequirementAttribute>().Select(a => a.Id);

                foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
                {
                    if (!IsTest(method)) continue;

                    var ids = method.GetCustomAttributes(typeof(RequirementAttribute), true)
                        .Cast<RequirementAttribute>().Select(a => a.Id)
                        .Concat(classRequirements)
                        .Distinct()
                        .ToList();
                    if (ids.Count == 0) continue;

                    var tc = method.GetCustomAttributes(typeof(TcAttribute), true).Cast<TcAttribute>().FirstOrDefault()?.Id ?? "";
                    foreach (var id in ids)
                        result.Add(new TestTrace(id, tc, type.Name, method.Name));
                }
            }
            return result;
        }

        /// <summary>요구사항 ID → 그 요구사항을 검증하는 테스트 목록.</summary>
        public static ILookup<string, TestTrace> ByRequirement(IEnumerable<TestTrace> traces)
        {
            if (traces == null) throw new ArgumentNullException(nameof(traces));
            return traces.ToLookup(t => t.RequirementId);
        }

        private static bool IsTest(MethodInfo method)
        {
            return method.GetCustomAttributes(true).Any(a =>
                a is TestAttribute || a is TestCaseAttribute || a is TestCaseSourceAttribute || a is TheoryAttribute);
        }

        private static IEnumerable<Type> SafeTypes(Assembly assembly)
        {
            try { return assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null); }
        }
    }
}
