using System;
using System.Collections.Generic;

namespace Testing.Shared.Fakes
{
    /// <summary>
    /// 미리 정해 둔 값을 순서대로 돌려주는 가짜 값 공급자. 값이 바닥나면 마지막으로 돌려준 값을 반복한다.
    /// 난수 공급자(IRandomSource 같은 인터페이스)의 Fake 를 만들 때 속을 이 클래스로 채우면 된다.
    /// 인터페이스를 직접 구현하지 않으므로 게임 코드를 참조하지 않는다.
    /// </summary>
    public sealed class ScriptedSequence<T>
    {
        private readonly Queue<T> _queue = new Queue<T>();
        private T _last;

        public ScriptedSequence(T initial = default(T)) { _last = initial; }

        /// <summary>아직 소비되지 않은 값의 개수.</summary>
        public int Remaining => _queue.Count;

        /// <summary>큐가 비어서 마지막 값을 다시 돌려준 횟수. 시험이 예상보다 값을 더 많이 소비했는지 확인하는 데 쓴다.</summary>
        public int RepeatedCount { get; private set; }

        public ScriptedSequence<T> Enqueue(params T[] values)
        {
            if (values == null) throw new ArgumentNullException(nameof(values));
            foreach (var v in values) _queue.Enqueue(v);
            return this;
        }

        public T Next()
        {
            if (_queue.Count > 0) _last = _queue.Dequeue();
            else RepeatedCount++;
            return _last;
        }
    }
}
