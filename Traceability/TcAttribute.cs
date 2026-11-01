using System;
using NUnit.Framework;

namespace Testing.Shared.Traceability
{
    /// <summary>
    /// 테스트 케이스 문서(엑셀)의 TC ID 를 붙인다. 예: <c>[Test, Tc("ORDER-012")]</c>.
    /// NUnit Property("TC", id) 로도 저장되어 결과 XML 에서 그대로 읽힌다.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public sealed class TcAttribute : PropertyAttribute
    {
        public const string PropertyName = "TC";

        public string Id { get; }

        public TcAttribute(string id) : base(PropertyName, id)
        {
            Id = id;
        }
    }
}
