using NUnit.Framework;

namespace Testing.Shared.Asserts
{
    /// <summary>
    /// 자주 되풀이되는 비교를 한 줄로 줄인 Assert 도우미. 실패하면 NUnit 의 AssertionException 이 나므로
    /// Unity Test Runner 에서 일반 Assert 와 똑같이 보인다.
    /// </summary>
    public static class Check
    {
        /// <summary>actual 이 expected 와 tolerance 이내로 같아야 한다.</summary>
        public static void Approx(float actual, float expected, float tolerance = Tolerance.Default)
        {
            Assert.That(actual, Is.EqualTo(expected).Within(tolerance));
        }

        /// <summary>실패 메시지에 상황을 덧붙이고 싶을 때.</summary>
        public static void Approx(float actual, float expected, float tolerance, string message)
        {
            Assert.That(actual, Is.EqualTo(expected).Within(tolerance), message);
        }

        /// <summary>actual 이 [min, max] 안에 있어야 한다 (양 끝 포함).</summary>
        public static void InRange(float actual, float min, float max)
        {
            Assert.That(actual, Is.InRange(min, max));
        }
    }
}
