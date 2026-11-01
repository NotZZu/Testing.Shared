using System;

namespace Testing.Shared.Fakes
{
    /// <summary>
    /// 가상 시계. 실제 시간을 읽지 않고, 테스트가 정한 만큼만 시간을 흘린다.
    /// Tick(deltaSeconds) 형태로 시간을 주입받는 코드를 같은 결과로 반복 검증하는 데 쓴다.
    /// </summary>
    public sealed class VirtualClock
    {
        private const double Epsilon = 1e-6;

        /// <summary>시계가 시작한 뒤 흐른 시간(초).</summary>
        public double Now { get; private set; }

        /// <summary>시간을 seconds 만큼 흘린다.</summary>
        public void Advance(float seconds)
        {
            if (seconds < 0f) throw new ArgumentOutOfRangeException(nameof(seconds), "시간은 되돌릴 수 없다.");
            Now += seconds;
        }

        /// <summary>
        /// totalSeconds 동안 stepSeconds 간격으로 tick(델타)를 반복 호출한다.
        /// 나누어떨어지지 않으면 마지막에 남은 시간만큼 한 번 더 호출한다. 호출한 횟수를 돌려준다.
        /// 예: RunFor(49f, 1f, dt =&gt; board.Tick(dt, ...)) 는 1초짜리 틱을 49번 호출한다.
        /// </summary>
        public int RunFor(float totalSeconds, float stepSeconds, Action<float> tick)
        {
            if (tick == null) throw new ArgumentNullException(nameof(tick));
            if (totalSeconds < 0f) throw new ArgumentOutOfRangeException(nameof(totalSeconds));
            if (stepSeconds <= 0f) throw new ArgumentOutOfRangeException(nameof(stepSeconds));

            var steps = (int)Math.Floor(totalSeconds / (double)stepSeconds + Epsilon);
            for (var i = 0; i < steps; i++)
            {
                tick(stepSeconds);
                Now += stepSeconds;
            }

            var rest = totalSeconds - steps * (double)stepSeconds;
            if (rest > Epsilon)
            {
                tick((float)rest);
                Now += rest;
                steps++;
            }
            return steps;
        }
    }
}
