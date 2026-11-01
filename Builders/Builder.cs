using System;
using System.Collections.Generic;

namespace Testing.Shared.Builders
{
    /// <summary>
    /// 테스트 데이터 빌더의 공통 뼈대. 게임 타입을 모르므로 어떤 프로젝트에서도 쓸 수 있다.
    /// 프로젝트 쪽에서 <c>class RecipeBuilder : Builder&lt;RecipeBuilder, RecipeData&gt;</c> 처럼 상속해
    /// 기본값을 정해 두고, 테스트마다 달라지는 값만 바꿔 <see cref="Build"/> 한다.
    /// </summary>
    public abstract class Builder<TSelf, T> where TSelf : Builder<TSelf, T>
    {
        /// <summary>현재 설정값으로 대상 객체를 만든다. 호출할 때마다 새 객체여야 한다.</summary>
        protected abstract T Create();

        protected TSelf Self => (TSelf)this;

        public T Build() => Create();

        /// <summary>람다로 값을 바꾸고 자기 자신을 돌려준다. 속성 하나마다 메서드를 만들지 않아도 된다.</summary>
        public TSelf With(Action<TSelf> change)
        {
            if (change == null) throw new ArgumentNullException(nameof(change));
            change(Self);
            return Self;
        }

        /// <summary>같은 빌더로 count 개를 만든다. vary 가 있으면 매번 (빌더, 순번)을 받아 값을 바꾼 뒤 만든다.</summary>
        public List<T> BuildMany(int count, Action<TSelf, int> vary = null)
        {
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            var list = new List<T>(count);
            for (var i = 0; i < count; i++)
            {
                vary?.Invoke(Self, i);
                list.Add(Create());
            }
            return list;
        }
    }
}
