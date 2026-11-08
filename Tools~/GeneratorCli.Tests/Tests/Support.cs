using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Testing.Shared.Generator;

namespace Testing.Shared.Generator.Tests
{
    internal static class Fx
    {
        public static string Dir => Path.Combine(AppContext.BaseDirectory, "Fixtures");
        public static string Read(string rel) => File.ReadAllText(Path.Combine(Dir, rel), Encoding.UTF8);
        public static string Mock(string name) => Read(Path.Combine("Mock", name + ".json"));

        static ApiCatalog _catalog;
        public static ApiCatalog Catalog => _catalog ?? (_catalog = ApiCatalog.FromJson(Json.Parse(Read("api_catalog.json"))));

        static string _spec;
        public static string SpecContext
        {
            get
            {
                if (_spec != null) return _spec;
                var sections = (Dictionary<string, object>)((Dictionary<string, object>)Json.Parse(Read("context_sections.json")))["sections"];
                return _spec = string.Join("\n\n", sections.Select(kv => kv.Key + "\n" + kv.Value));
            }
        }

        static string Col(Dictionary<string, object> row, string key) => row.TryGetValue(key, out var v) && v != null ? v.ToString() : "";

        public static string Module(string id)
        {
            var list = (List<object>)((Dictionary<string, object>)Json.Parse(Read("requirements.json")))["requirements"];
            foreach (Dictionary<string, object> r in list) if ((string)r["id"] == id) return (string)r["module"];
            throw new InvalidOperationException("요구사항 없음: " + id);
        }

        public static RequirementInput Requirement(string id)
        {
            var root = (Dictionary<string, object>)Json.Parse(Read("requirements.json"));
            var list = (List<object>)root["requirements"];
            Dictionary<string, object> row = null;
            foreach (Dictionary<string, object> r in list) if ((string)r["id"] == id) row = r;
            if (row == null) throw new InvalidOperationException("요구사항 없음: " + id);

            var req = new RequirementInput
            {
                Id = id,
                RowText = id + " " + Col(row, "name") + "\n사전조건: " + Col(row, "precondition") + "\n입력: " + Col(row, "input") +
                          "\n처리: " + Col(row, "process") + "\n기대 결과: " + Col(row, "expected"),
                SpecContext = SpecContext,
            };
            var module = (string)row["module"];
            foreach (Dictionary<string, object> r in list)
                if ((string)r["module"] == module && (string)r["id"] != id)
                    req.Siblings.Add(r["id"] + " " + r["name"]);
            return req;
        }

        /// <summary>생성된 C# 소스의 문법 오류 목록(Unity 형식이 없어도 문법만 본다).</summary>
        public static List<string> SyntaxErrors(string source)
        {
            var tree = CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp9));
            return tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).ToList();
        }
    }

    /// <summary>미리 정해 둔 응답을 순서대로 돌려주는 모의 모델.</summary>
    internal sealed class ScriptedClient : ILlmClient
    {
        private readonly Dictionary<string, Queue<string>> _script = new Dictionary<string, Queue<string>>();
        public readonly List<LlmRequest> Requests = new List<LlmRequest>();

        public ScriptedClient Add(string requirementId, string stage, params string[] responses)
        {
            var key = requirementId + "/" + stage;
            if (!_script.ContainsKey(key)) _script[key] = new Queue<string>();
            foreach (var r in responses) _script[key].Enqueue(r);
            return this;
        }

        public LlmResponse Complete(LlmRequest request)
        {
            Requests.Add(request);
            var key = request.RequirementId + "/" + request.Stage;
            var q = _script[key];
            // 마지막 응답은 소진하지 않고 계속 돌려준다(끝까지 틀리는 모델 흉내).
            var text = q.Count > 1 ? q.Dequeue() : q.Peek();
            return new LlmResponse { Text = text, InputTokens = (request.System.Length + request.User.Length) / 2, OutputTokens = text.Length / 2 };
        }
    }
}
