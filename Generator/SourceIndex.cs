using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Testing.Shared.Generator
{
    /// <summary>
    /// v73: 게임 소스(.cs)에서 시험 진입점 메서드의 구현과 그 클래스의 필드 선언을 뽑는다.
    /// 2단계(계획)에서 모델이 준비 조건(무엇을 만들고 어떤 값을 넣어야 진입점이 원하는 경로로 가는지)을 맞추도록 보여 준다.
    /// 기대값은 여전히 TC 설계와 명세 근거를 따른다.
    /// </summary>
    public sealed class SourceIndex
    {
        private sealed class ClassSource
        {
            public string Name;
            public string BaseName;
            public string Text;   // 클래스 선언부터 닫는 괄호까지
        }

        private readonly Dictionary<string, ClassSource> _classes = new Dictionary<string, ClassSource>();

        public int ClassCount => _classes.Count;

        public static SourceIndex FromDirectory(string dir)
        {
            var index = new SourceIndex();
            foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
                index.AddFile(File.ReadAllText(file, Encoding.UTF8));
            return index;
        }

        private static readonly Regex ClassDecl = new Regex(
            @"^[ \t]*(?:\[[^\]\r\n]*\][ \t]*)*(?:(?:public|internal|private|protected|abstract|sealed|static|partial)\s+)*(?:class|struct)\s+([A-Za-z_][A-Za-z0-9_]*)(?:\s*<[^>]*>)?\s*(?::\s*([A-Za-z_][A-Za-z0-9_.]*))?",
            RegexOptions.Multiline);

        public void AddFile(string text)
        {
            text = text.Replace("\r\n", "\n");   // 정규식의 $ 는 \n 앞에서만 맞는다
            foreach (Match m in ClassDecl.Matches(text))
            {
                var open = text.IndexOf('{', m.Index + m.Length);
                if (open < 0) continue;
                var close = MatchBrace(text, open);
                if (close < 0) continue;
                var name = m.Groups[1].Value;
                if (_classes.ContainsKey(name)) continue;
                var baseName = m.Groups[2].Success ? m.Groups[2].Value.Split('.').Last() : null;
                _classes[name] = new ClassSource { Name = name, BaseName = baseName, Text = text.Substring(m.Index, close - m.Index + 1) };
            }
        }

        private IEnumerable<ClassSource> Chain(string className)
        {
            var seen = new HashSet<string>();
            for (var c = Get(className); c != null && seen.Add(c.Name); c = c.BaseName == null ? null : Get(c.BaseName))
                yield return c;
        }

        private ClassSource Get(string name) => name != null && _classes.TryGetValue(name, out var c) ? c : null;

        private static readonly HashSet<string> NotTypes = new HashSet<string> { "return", "new", "await", "throw", "else", "if", "while", "for", "foreach", "switch", "using", "lock", "catch", "case", "var" };

        /// <summary>클래스(와 기본 클래스)에서 이름이 method 인 메서드 선언들의 원문. 없으면 빈 목록.</summary>
        public List<string> MethodSources(string className, string method)
        {
            var result = new List<string>();
            foreach (var c in Chain(className))
            {
                var decl = new Regex(@"^[ \t]*(?:(?:public|private|protected|internal|static|virtual|override|abstract|sealed|async|new|unsafe|extern)\s+)*([A-Za-z_][A-Za-z0-9_<>,\[\]\.\? ]*?)\s+" + Regex.Escape(method) + @"\s*\(",
                    RegexOptions.Multiline);
                foreach (Match m in decl.Matches(c.Text))
                {
                    var type = m.Groups[1].Value.Trim().Split(' ').Last();
                    if (NotTypes.Contains(type)) continue;
                    var paren = c.Text.IndexOf('(', m.Index + m.Length - 1);
                    var closeParen = MatchParen(c.Text, paren);
                    if (closeParen < 0) continue;
                    var k = SkipSpace(c.Text, closeParen + 1);
                    if (k >= c.Text.Length) continue;
                    int end;
                    if (c.Text[k] == '{') end = MatchBrace(c.Text, k);
                    else if (c.Text[k] == '=' && k + 1 < c.Text.Length && c.Text[k + 1] == '>') end = c.Text.IndexOf(';', k);
                    else if (c.Text[k] == ';') continue;     // 추상 선언
                    else continue;                           // 호출이나 다른 구문
                    if (end < 0) continue;
                    result.Add(Dedent(c.Text.Substring(m.Index, end - m.Index + 1)));
                }
                if (result.Count > 0) break;
            }
            return result;
        }

        private static readonly Regex FieldDecl = new Regex(
            @"^[ \t]*(?:\[[^\]\r\n]*\][ \t]*)*(?:(?:private|protected|public|internal|static|readonly|const)\s+)+[A-Za-z_][A-Za-z0-9_<>,\[\]\.\? ]*\s+[A-Za-z_][A-Za-z0-9_]*\s*(?:=[^;{}\r\n]*)?;[^\r\n]*$",
            RegexOptions.Multiline);

        /// <summary>클래스(와 기본 클래스)의 필드 선언 줄(초기값 포함). 프로퍼티와 메서드는 뺀다.</summary>
        public List<string> FieldLines(string className)
        {
            var lines = new List<string>();
            foreach (var c in Chain(className))
            {
                var body = TopLevelOnly(c.Text);
                foreach (Match m in FieldDecl.Matches(body))
                {
                    var line = m.Value.Trim();
                    if (line.Contains("=>")) continue;
                    lines.Add(line + (c.Name != className ? "  // " + c.Name : ""));
                }
            }
            return lines;
        }

        private static readonly Regex CallName = new Regex(@"(?<![\.\w])([A-Za-z_][A-Za-z0-9_]*)\s*\(");

        /// <summary>
        /// 진입점("Class.Method") 목록의 구현과 필드 선언을 한 덩어리로 만든다. 진입점 본문이 같은 클래스의 다른 메서드를 부르면
        /// 그 메서드도 한 단계만 더 붙인다. maxChars 를 넘으면 뒤의 것부터 뺀다. 아무것도 못 찾으면 빈 문자열.
        /// </summary>
        public string Excerpt(IEnumerable<string> seamMethods, int maxChars)
        {
            var byClass = new List<KeyValuePair<string, List<string>>>();
            foreach (var sm in seamMethods ?? Enumerable.Empty<string>())
            {
                var dot = sm.LastIndexOf('.');
                if (dot <= 0) continue;
                var cls = sm.Substring(0, dot);
                var method = sm.Substring(dot + 1);
                var entry = byClass.FirstOrDefault(p => p.Key == cls);
                if (entry.Key == null) { entry = new KeyValuePair<string, List<string>>(cls, new List<string>()); byClass.Add(entry); }
                if (!entry.Value.Contains(method)) entry.Value.Add(method);
            }

            var sb = new StringBuilder();
            foreach (var pair in byClass)
            {
                if (Get(pair.Key) == null) continue;
                var parts = new List<string>();
                var done = new HashSet<string>();
                var primary = new List<string>();
                foreach (var m in pair.Value)
                    if (done.Add(m)) primary.AddRange(MethodSources(pair.Key, m));
                if (primary.Count == 0) continue;
                var called = new List<string>();
                foreach (var src in primary)
                    foreach (Match cm in CallName.Matches(src))
                    {
                        var name = cm.Groups[1].Value;
                        if (done.Contains(name) || NotTypes.Contains(name) || name == "nameof" || name == "typeof") continue;
                        var bodies = MethodSources(pair.Key, name);
                        if (bodies.Count == 0) continue;
                        done.Add(name);
                        called.AddRange(bodies);
                    }

                var head = new StringBuilder();
                head.Append("// ").Append(pair.Key).Append(" 필드\n");
                foreach (var f in FieldLines(pair.Key)) head.Append(f).Append('\n');
                head.Append('\n');
                var block = new StringBuilder(head.ToString());
                foreach (var src in primary.Concat(called))
                {
                    if (sb.Length + block.Length + src.Length + 2 > maxChars) break;
                    block.Append(src).Append("\n\n");
                }
                if (block.Length == head.Length) continue;
                if (sb.Length + block.Length > maxChars) break;
                sb.Append(block);
            }
            return sb.ToString().TrimEnd();
        }

        // ---- 텍스트 도구 ----

        private static int SkipSpace(string s, int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            return i;
        }

        private static int MatchParen(string s, int open) => MatchPair(s, open, '(', ')');

        private static int MatchBrace(string s, int open) => MatchPair(s, open, '{', '}');

        /// <summary>문자열, 문자, 주석 안의 괄호는 세지 않는다.</summary>
        private static int MatchPair(string s, int open, char o, char c)
        {
            if (open < 0 || open >= s.Length || s[open] != o) return -1;
            var depth = 0;
            for (var i = open; i < s.Length; i++)
            {
                var ch = s[i];
                if (ch == '/' && i + 1 < s.Length && s[i + 1] == '/') { i = s.IndexOf('\n', i); if (i < 0) return -1; continue; }
                if (ch == '/' && i + 1 < s.Length && s[i + 1] == '*') { i = s.IndexOf("*/", i + 2, StringComparison.Ordinal); if (i < 0) return -1; i++; continue; }
                if (ch == '"')
                {
                    var verbatim = i > 0 && s[i - 1] == '@';
                    for (i++; i < s.Length; i++)
                    {
                        if (!verbatim && s[i] == '\\') { i++; continue; }
                        if (s[i] == '"') { if (verbatim && i + 1 < s.Length && s[i + 1] == '"') { i++; continue; } break; }
                    }
                    continue;
                }
                if (ch == '\'')
                {
                    for (i++; i < s.Length && s[i] != '\''; i++) if (s[i] == '\\') i++;
                    continue;
                }
                if (ch == o) depth++;
                else if (ch == c && --depth == 0) return i;
            }
            return -1;
        }

        /// <summary>클래스 본문에서 중첩 블록(메서드 본문 등) 안을 공백으로 지워 최상위 선언만 남긴다.</summary>
        private static string TopLevelOnly(string classText)
        {
            var open = classText.IndexOf('{');
            if (open < 0) return "";
            var chars = classText.ToCharArray();
            var i = open + 1;
            while (i < chars.Length)
            {
                if (chars[i] == '{')
                {
                    var end = MatchBrace(classText, i);
                    if (end < 0) break;
                    for (var k = i; k <= end; k++) if (chars[k] != '\n') chars[k] = ' ';
                    i = end + 1;
                    continue;
                }
                i++;
            }
            return new string(chars, open + 1, chars.Length - open - 1);
        }

        private static string Dedent(string text)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n');
            var indent = lines.Where(l => l.Trim().Length > 0).Select(l => l.Length - l.TrimStart().Length).DefaultIfEmpty(0).Min();
            return string.Join("\n", lines.Select(l => l.Length >= indent ? l.Substring(indent) : l.TrimStart()));
        }
    }
}
