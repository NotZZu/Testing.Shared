// Generator 모듈 Validation.cs 의 사본이다(위 TriageJson.cs 와 같은 이유).
using System;
using System.Collections.Generic;
using System.Text;

namespace Testing.Shared.Triage
{
    /// <summary>검증에서 찾은 문제 하나. Path 는 JSON 안의 위치(예: cases[0].steps[2].method).</summary>
    public sealed class Issue
    {
        public string Path { get; }
        public string Message { get; }

        public Issue(string path, string message)
        {
            Path = path;
            Message = message;
        }

        public override string ToString() => Path + ": " + Message;
    }

    public sealed class ValidationResult
    {
        private readonly List<Issue> _issues = new List<Issue>();

        public IReadOnlyList<Issue> Issues => _issues;
        public bool IsValid => _issues.Count == 0;

        public void Add(string path, string message) => _issues.Add(new Issue(path, message));

        public void AddRange(IEnumerable<Issue> issues) => _issues.AddRange(issues);

        /// <summary>모델에게 되돌려 줄 오류 설명. 한 번에 너무 많이 주면 혼란스러우므로 앞쪽 일부만 담는다.</summary>
        public string ToFeedback(int max = 12)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < _issues.Count && i < max; i++)
                sb.Append("- ").Append(_issues[i]).Append('\n');
            if (_issues.Count > max)
                sb.Append("- (이하 ").Append(_issues.Count - max).Append("건 생략)\n");
            return sb.ToString();
        }
    }

    /// <summary>JSON 객체의 키와 값 형식을 검사하는 작은 도구.</summary>
    internal sealed class Checker
    {
        private readonly ValidationResult _result;

        public Checker(ValidationResult result) { _result = result; }

        public void Fail(string path, string message) => _result.Add(path, message);

        public Dictionary<string, object> Object(object value, string path, string[] required, string[] optional)
        {
            var obj = value as Dictionary<string, object>;
            if (obj == null)
            {
                Fail(path, "객체여야 하는데 " + JsonRead.TypeName(value) + " 이다");
                return null;
            }

            foreach (var key in required)
                if (!obj.ContainsKey(key)) Fail(path, "필수 키 '" + key + "' 가 없다");

            var allowed = new HashSet<string>(required);
            allowed.UnionWith(optional);
            foreach (var key in obj.Keys)
                if (!allowed.Contains(key)) Fail(path + "." + key, "허용되지 않는 키다");

            return obj;
        }

        public string String(Dictionary<string, object> obj, string key, string path, int minLength = 1)
        {
            if (!obj.TryGetValue(key, out var v)) return null;
            if (!(v is string s))
            {
                Fail(path + "." + key, "문자열이어야 하는데 " + JsonRead.TypeName(v) + " 이다");
                return null;
            }

            if (s.Length < minLength) Fail(path + "." + key, "길이가 " + minLength + " 이상이어야 한다");
            return s;
        }

        public int? Int(Dictionary<string, object> obj, string key, string path)
        {
            if (!obj.TryGetValue(key, out var v)) return null;
            if (v is double d && d == System.Math.Floor(d) && d >= 0 && d < 100000) return (int)d;
            Fail(path + "." + key, "0 이상의 정수여야 한다");
            return null;
        }

        public List<object> Array(Dictionary<string, object> obj, string key, string path, int min, int max)
        {
            if (!obj.TryGetValue(key, out var v)) return null;
            if (!(v is List<object> list))
            {
                Fail(path + "." + key, "배열이어야 하는데 " + JsonRead.TypeName(v) + " 이다");
                return null;
            }

            if (list.Count < min) Fail(path + "." + key, "원소가 " + min + "개 이상이어야 한다");
            if (list.Count > max) Fail(path + "." + key, "원소가 " + max + "개 이하여야 한다");
            return list;
        }
    }
}
