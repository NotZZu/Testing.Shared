using System;
using NUnit.Framework;

namespace Testing.Shared.Traceability
{
    /// <summary>
    /// 테스트가 검증하는 요구사항 ID 를 붙인다. 예: <c>[Test, Requirement("FR-ORDER-006")]</c>.
    /// NUnit 의 Category 로도 동작하므로 Test Runner 검색창과 --where "cat == FR-ORDER-006" 필터를 그대로 쓸 수 있다.
    /// 한 테스트가 요구사항 여러 개를 검증하면 여러 번 붙인다.
    /// Unity 의 NUnit 은 Category 이름에 , ! + - 를 허용하지 않는다(그러면 테스트가 실행되지 않는다).
    /// 그래서 Category 에는 이 문자를 _ 로 바꾼 이름(FR-ORDER-006 → FR_ORDER_006)을 넣고, 원래 ID 는 <see cref="Id"/> 에 그대로 둔다.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
    public sealed class RequirementAttribute : CategoryAttribute
    {
        public string Id { get; }

        public RequirementAttribute(string id) : base(ToCategoryName(id))
        {
            Id = id;
        }

        /// <summary>NUnit 이 Category 이름으로 받아들이는 형태로 바꾼다.</summary>
        public static string ToCategoryName(string id)
        {
            if (id == null) throw new ArgumentNullException(nameof(id));
            return id.Trim().Replace('-', '_').Replace(',', '_').Replace('!', '_').Replace('+', '_');
        }
    }
}
