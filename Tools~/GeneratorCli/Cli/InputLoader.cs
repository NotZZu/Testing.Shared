using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Testing.Shared.Generator;

namespace Testing.Shared.Generator.Cli
{
    /// <summary>게임 쪽 입력 파일(requirements, context_sections, seams, api_catalog)에서 생성 대상을 만든다.</summary>
    public sealed class GenerationInputs
    {
        public ApiCatalog Catalog;
        public Dictionary<string, Dictionary<string, object>> Requirements = new Dictionary<string, Dictionary<string, object>>();
        public Dictionary<string, Dictionary<string, object>> Seams = new Dictionary<string, Dictionary<string, object>>();
        public Dictionary<string, string> SeamClassText = new Dictionary<string, string>();
        public string SpecContext;
        public List<string> AllIds = new List<string>();
        public List<string> ExtraUsings = new List<string>();
        public List<string> ExcludeUsings = new List<string>();

        /// <summary>--examples 로 읽은 검증된 case 모음. null 이면 예시를 넣지 않는다.</summary>
        public ExamplePool Examples;

        /// <summary>v73: --source 로 읽은 게임 소스 색인. null 이면 구현 발췌를 넣지 않는다.</summary>
        public SourceIndex Source;

        /// <summary>v73: 요구사항당 구현 발췌 최대 글자 수.</summary>
        public int SourceMaxChars = 3500;

        public void LoadSource(string dir) => Source = SourceIndex.FromDirectory(dir);

        public void LoadExamples(string path) => Examples = ExamplePool.FromJson(Json.Parse(File.ReadAllText(path, Encoding.UTF8)));

        public static GenerationInputs Load(string dir)
        {
            var g = new GenerationInputs();
            g.Catalog = ApiCatalog.FromJson(Json.Parse(Read(dir, "api_catalog.json")));

            var req = (Dictionary<string, object>)Json.Parse(Read(dir, "requirements.json"));
            foreach (Dictionary<string, object> r in (List<object>)req["requirements"])
            {
                var id = (string)r["id"];
                g.Requirements[id] = r;
                g.AllIds.Add(id);
            }

            var seams = (Dictionary<string, object>)Json.Parse(Read(dir, "seams.json"));
            foreach (Dictionary<string, object> s in (List<object>)seams["items"]) g.Seams[(string)s["id"]] = s;
            if (seams.TryGetValue("classes", out var sc) && sc is Dictionary<string, object> scd)
                foreach (var kv in scd) g.SeamClassText[kv.Key] = kv.Value as string ?? "";

            var sections = (Dictionary<string, object>)((Dictionary<string, object>)Json.Parse(Read(dir, "context_sections.json")))["sections"];
            g.SpecContext = string.Join("\n\n", sections.Select(kv => kv.Key + "\n" + kv.Value));

            // 선택 설정: 생성 파일 using 을 더하거나 뺀다. 파일이 없으면 카탈로그에서 자동 수집한 것만 쓴다.
            var configPath = Path.Combine(dir, "generator.config.json");
            if (File.Exists(configPath))
            {
                var cfg = (Dictionary<string, object>)Json.Parse(File.ReadAllText(configPath, Encoding.UTF8));
                if (cfg.TryGetValue("extraUsings", out var eu) && eu is List<object> el) g.ExtraUsings.AddRange(el.OfType<string>());
                if (cfg.TryGetValue("excludeUsings", out var xu) && xu is List<object> xl) g.ExcludeUsings.AddRange(xl.OfType<string>());
            }
            return g;
        }

        private static string Read(string dir, string name) => File.ReadAllText(Path.Combine(dir, name), Encoding.UTF8);

        // 카탈로그에 companions 가 없을 때만 쓰는 예전 방식의 보조 클래스 표(하위 호환용)
        private static readonly Dictionary<string, string[]> Support = new Dictionary<string, string[]>
        {
            { "IngredientItem", new[] { "IngredientDefinition" } },
            { "CuttingStation", new[] { "IngredientItem", "IngredientDefinition" } },
            { "StoveStation", new[] { "IngredientItem", "IngredientDefinition" } },
            { "TrashStation", new[] { "IngredientItem", "IngredientDefinition" } },
            { "PlateDispenser", new[] { "IngredientItem", "IngredientDefinition" } },
            { "PlayerInteraction", new[] { "PlayerHands", "IngredientItem", "IngredientDefinition" } },
            { "PlayerDropThrow", new[] { "PlayerHands", "IngredientItem", "IngredientDefinition" } },
        };

        public List<BatchItem> Items(IEnumerable<string> ids)
        {
            var items = new List<BatchItem>();
            foreach (var id in ids)
            {
                if (!Requirements.TryGetValue(id, out var row)) throw new ArgumentException("요구사항을 찾을 수 없다: " + id);
                var module = Col(row, "module");

                var input = new RequirementInput
                {
                    Id = id,
                    RowText = id + " " + Col(row, "name") + "\n사전조건: " + Col(row, "precondition") + "\n입력: " + Col(row, "input")
                              + "\n처리: " + Col(row, "process") + "\n기대 결과: " + Col(row, "expected"),
                    SpecContext = SpecContext,
                };
                foreach (var otherId in AllIds)
                    if (otherId != id && Col(Requirements[otherId], "module") == module)
                        input.Siblings.Add(otherId + " " + Col(Requirements[otherId], "name"));

                var cls = Seams.TryGetValue(id, out var seam) ? Col(seam, "class") : "";
                if (seam != null && seam.TryGetValue("targets", out var tg) && tg is List<object> tl)
                {
                    var hint = new StringBuilder();
                    foreach (var t in tl.OfType<string>())
                    {
                        hint.Append("- ").Append(t).Append('\n');
                        foreach (Match mm in Regex.Matches(t, @"\b([A-Z][A-Za-z0-9]*)\.([A-Za-z_][A-Za-z0-9_]*)\s*\("))
                            input.SeamMethods.Add(mm.Groups[1].Value + "." + mm.Groups[2].Value);
                    }
                    var note = Col(seam, "note");
                    if (note.Length > 0) hint.Append("- 메모: ").Append(note).Append('\n');
                    if (cls.Length > 0) hint.Append("- 분류 ").Append(cls).Append(SeamClassText.TryGetValue(cls, out var ct) && ct.Length > 0 ? ": " + ct : "").Append('\n');
                    input.SeamHint = hint.ToString();
                    input.SeamClass = cls;
                }
                var targets = TargetClasses(seam);
                if (Examples != null) input.Examples = ExamplePool.Format(Examples.Select(id, module, targets));
                if (Source != null && input.SeamMethods.Count > 0) input.SourceExcerpt = Source.Excerpt(input.SeamMethods, SourceMaxChars);
                // C 분류와, Core 카탈로그가 아직 없는 기존 시험 대상은 TC 설계만 만든다.
                var designOnly = cls == "C" || cls == "EXISTING" || targets.Count == 0;

                items.Add(new BatchItem { Requirement = input, Module = module, TargetClasses = designOnly ? null : targets, DesignOnly = designOnly });
            }
            return items;
        }

        /// <summary>요구사항 하나의 시험 대상 클래스(보조 클래스 포함). 설계만 만드는 분류여도 계산해 돌려준다.</summary>
        public List<string> TargetClassesOf(string id) => TargetClasses(Seams.TryGetValue(id, out var seam) ? seam : null);

        private List<string> TargetClasses(Dictionary<string, object> seam)
        {
            var result = new List<string>();
            if (seam == null || !(seam.TryGetValue("targets", out var t) && t is List<object> list)) return result;

            foreach (var entry in list)
                foreach (Match m in Regex.Matches((string)entry, @"\b([A-Z][A-Za-z0-9]*)\."))
                    Add(result, m.Groups[1].Value);

            // 보조 클래스는 카탈로그의 companions 를 우선 쓰고, 적힌 것이 없는 클래스만 예전 표로 채운다.
            foreach (var c in result.ToList())
            {
                var companions = Catalog.CompanionsOf(c);
                if (companions.Count > 0) { foreach (var e in companions) Add(result, e); }
                else if (Support.TryGetValue(c, out var extra)) foreach (var e in extra) Add(result, e);
            }

            return result;
        }

        private void Add(List<string> list, string name)
        {
            if (Catalog.Has(name) && !list.Contains(name)) list.Add(name);
        }

        private static string Col(Dictionary<string, object> row, string key) => row.TryGetValue(key, out var v) && v != null ? v.ToString() : "";
    }
}
