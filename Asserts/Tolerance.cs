namespace Testing.Shared.Asserts
{
    /// <summary>
    /// 부동소수점 비교에 쓰는 허용 오차. 테스트마다 0.0001f, 0.00001f 를 새로 쓰지 않도록 이름을 붙였다.
    /// </summary>
    public static class Tolerance
    {
        /// <summary>선형 보간처럼 계산 결과가 수식에 가까운 값 (1e-5).</summary>
        public const float Tight = 0.00001f;

        /// <summary>일반적인 float 연산 결과 (1e-4).</summary>
        public const float Default = 0.0001f;

        /// <summary>곱셈이 여러 번 겹친 값이나 소수점 둘째 자리까지만 확인할 때 (1e-2).</summary>
        public const float Loose = 0.01f;
    }
}
