// Generator 모듈 Json.cs 의 사본이다. 모듈끼리 직접 참조하지 않는 원칙 때문에 복사해 두었고, 세 번째 모듈이 필요로 하면 공통화를 검토한다.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Testing.Shared.Triage
{
    /// <summary>JSON 파싱 실패. 위치(문자 인덱스)를 함께 알려 준다.</summary>
    public sealed class JsonParseException : Exception
    {
        public int Position { get; }

        public JsonParseException(string message, int position) : base(message + " (위치 " + position + ")")
        {
            Position = position;
        }
    }

    /// <summary>
    /// 이 모듈이 쓰는 아주 작은 JSON 파서.
    /// Unity 에 System.Text.Json 이 없고 다른 라이브러리에 기대지 않기 위해 직접 둔다.
    /// 결과 형식: Dictionary&lt;string, object&gt;, List&lt;object&gt;, string, double, bool, null.
    /// </summary>
    public static class Json
    {
        public static object Parse(string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            var p = new Parser(text);
            p.SkipWs();
            var value = p.ParseValue();
            p.SkipWs();
            if (!p.End) throw new JsonParseException("JSON 뒤에 불필요한 문자가 있다", p.Pos);
            return value;
        }

        /// <summary>
        /// LLM 응답에서 JSON 본문만 꺼낸다. 코드 펜스(```json)와 앞뒤 설명을 걷어 낸다.
        /// 첫 '{' 부터 짝이 맞는 '}' 까지를 JSON 으로 본다.
        /// </summary>
        public static string ExtractObject(string response)
        {
            if (response == null) return null;

            var start = response.IndexOf('{');
            if (start < 0) return null;

            var depth = 0;
            var inString = false;
            for (var i = start; i < response.Length; i++)
            {
                var c = response[i];
                if (inString)
                {
                    if (c == '\\') i++;
                    else if (c == '"') inString = false;
                    continue;
                }

                if (c == '"') inString = true;
                else if (c == '{') depth++;
                else if (c == '}')
                {
                    depth--;
                    if (depth == 0) return response.Substring(start, i - start + 1);
                }
            }

            // 짝이 안 맞으면 잘린 응답이다. 호출한 쪽이 파싱 오류로 처리하도록 나머지를 그대로 준다.
            return response.Substring(start);
        }

        /// <summary>파싱한 값을 다시 JSON 문자열로 만든다(들여쓰기 없음). 키 순서는 유지된다.</summary>
        public static string ReSerialize(object value)
        {
            var sb = new System.Text.StringBuilder();
            Write(sb, value);
            return sb.ToString();
        }

        private static void Write(System.Text.StringBuilder sb, object v)
        {
            switch (v)
            {
                case null: sb.Append("null"); break;
                case string s: sb.Append(Quote(s)); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case double d: sb.Append(d.ToString("R", System.Globalization.CultureInfo.InvariantCulture)); break;
                case List<object> list:
                    sb.Append('[');
                    for (var i = 0; i < list.Count; i++) { if (i > 0) sb.Append(','); Write(sb, list[i]); }
                    sb.Append(']');
                    break;
                case Dictionary<string, object> obj:
                    sb.Append('{');
                    var first = true;
                    foreach (var kv in obj)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        sb.Append(Quote(kv.Key)).Append(':');
                        Write(sb, kv.Value);
                    }
                    sb.Append('}');
                    break;
                default: sb.Append(Quote(v.ToString())); break;
            }
        }

        public static string Quote(string s)
        {
            var sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        private sealed class Parser
        {
            private readonly string _s;
            public int Pos;

            public Parser(string s) { _s = s; }

            public bool End => Pos >= _s.Length;

            public void SkipWs()
            {
                while (Pos < _s.Length && char.IsWhiteSpace(_s[Pos])) Pos++;
            }

            public object ParseValue()
            {
                if (End) throw new JsonParseException("값이 필요한데 문서가 끝났다(응답이 잘렸을 수 있다)", Pos);

                var c = _s[Pos];
                switch (c)
                {
                    case '{': return ParseObject();
                    case '[': return ParseArray();
                    case '"': return ParseString();
                    case 't': Expect("true"); return true;
                    case 'f': Expect("false"); return false;
                    case 'n': Expect("null"); return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber();
                        throw new JsonParseException("예상하지 못한 문자 '" + c + "'", Pos);
                }
            }

            private void Expect(string word)
            {
                if (string.CompareOrdinal(_s, Pos, word, 0, word.Length) != 0)
                    throw new JsonParseException("'" + word + "' 가 필요하다", Pos);
                Pos += word.Length;
            }

            private Dictionary<string, object> ParseObject()
            {
                var result = new Dictionary<string, object>();
                Pos++; // {
                SkipWs();
                if (!End && _s[Pos] == '}') { Pos++; return result; }

                while (true)
                {
                    SkipWs();
                    if (End || _s[Pos] != '"') throw new JsonParseException("키(문자열)가 필요하다", Pos);
                    var key = ParseString();
                    SkipWs();
                    if (End || _s[Pos] != ':') throw new JsonParseException("':' 가 필요하다", Pos);
                    Pos++;
                    SkipWs();
                    var value = ParseValue();
                    if (result.ContainsKey(key)) throw new JsonParseException("같은 키가 두 번 나온다: " + key, Pos);
                    result[key] = value;
                    SkipWs();
                    if (End) throw new JsonParseException("객체가 닫히지 않았다", Pos);
                    if (_s[Pos] == ',') { Pos++; continue; }
                    if (_s[Pos] == '}') { Pos++; return result; }
                    throw new JsonParseException("',' 또는 '}' 가 필요하다", Pos);
                }
            }

            private List<object> ParseArray()
            {
                var result = new List<object>();
                Pos++; // [
                SkipWs();
                if (!End && _s[Pos] == ']') { Pos++; return result; }

                while (true)
                {
                    SkipWs();
                    result.Add(ParseValue());
                    SkipWs();
                    if (End) throw new JsonParseException("배열이 닫히지 않았다", Pos);
                    if (_s[Pos] == ',') { Pos++; continue; }
                    if (_s[Pos] == ']') { Pos++; return result; }
                    throw new JsonParseException("',' 또는 ']' 가 필요하다", Pos);
                }
            }

            private string ParseString()
            {
                Pos++; // "
                var sb = new StringBuilder();
                while (true)
                {
                    if (End) throw new JsonParseException("문자열이 닫히지 않았다", Pos);
                    var c = _s[Pos++];
                    if (c == '"') return sb.ToString();
                    if (c != '\\') { sb.Append(c); continue; }

                    if (End) throw new JsonParseException("이스케이프가 끝났다", Pos);
                    var e = _s[Pos++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (Pos + 4 > _s.Length) throw new JsonParseException("\\u 뒤에 16진수 4자리가 필요하다", Pos);
                            var hex = _s.Substring(Pos, 4);
                            if (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                                throw new JsonParseException("\\u 뒤가 16진수가 아니다", Pos);
                            sb.Append((char)code);
                            Pos += 4;
                            break;
                        default:
                            throw new JsonParseException("알 수 없는 이스케이프 \\" + e, Pos);
                    }
                }
            }

            private double ParseNumber()
            {
                var start = Pos;
                if (_s[Pos] == '-') Pos++;
                while (Pos < _s.Length && (char.IsDigit(_s[Pos]) || _s[Pos] == '.' || _s[Pos] == 'e' || _s[Pos] == 'E' || _s[Pos] == '+' || _s[Pos] == '-')) Pos++;
                var token = _s.Substring(start, Pos - start);
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                    throw new JsonParseException("숫자가 아니다: " + token, start);
                return number;
            }
        }
    }

    /// <summary>파싱된 JSON 트리를 읽는 도우미.</summary>
    public static class JsonRead
    {
        public static Dictionary<string, object> AsObject(object o) => o as Dictionary<string, object>;
        public static List<object> AsArray(object o) => o as List<object>;

        public static string TypeName(object o)
        {
            if (o == null) return "null";
            if (o is Dictionary<string, object>) return "객체";
            if (o is List<object>) return "배열";
            if (o is string) return "문자열";
            if (o is double) return "숫자";
            if (o is bool) return "불리언";
            return o.GetType().Name;
        }
    }
}
