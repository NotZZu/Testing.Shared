using System;
using System.Collections.Generic;
using System.Text;

namespace Testing.Shared.Generator.Cli
{
    public sealed class HttpCall
    {
        public string Url;
        public Dictionary<string, string> Headers = new Dictionary<string, string>();
        public string Body;
    }

    /// <summary>요청 형식 어댑터: 요청 만들기와 응답 읽기. 네트워크는 건드리지 않는다.</summary>
    public interface IChatAdapter
    {
        HttpCall Build(ModelProfile profile, LlmRequest request, string apiKey);
        LlmResponse Parse(string responseBody);
    }

    public static class Adapters
    {
        public static IChatAdapter For(ModelProfile p)
        {
            switch (p.Format)
            {
                case "anthropic": return new AnthropicAdapter();
                case "gemini": return new GeminiAdapter();
                default: return new ChatAdapter();
            }
        }

        internal static string BaseUrl(ModelProfile p, string fallback)
        {
            var b = string.IsNullOrEmpty(p.BaseUrl) ? fallback : p.BaseUrl;
            return b.TrimEnd('/');
        }

        /// <summary>extra 의 항목을 target 에 겹쳐 쓴다. 양쪽이 객체이면 안쪽까지 합친다.</summary>
        internal static void Merge(Dictionary<string, object> target, Dictionary<string, object> extra)
        {
            if (extra == null) return;
            foreach (var kv in extra)
            {
                if (target.TryGetValue(kv.Key, out var cur) && cur is Dictionary<string, object> a && kv.Value is Dictionary<string, object> b)
                    Merge(a, b);
                else
                    target[kv.Key] = kv.Value;
            }
        }

        internal static Dictionary<string, object> Obj(params object[] pairs)
        {
            var d = new Dictionary<string, object>();
            for (var i = 0; i < pairs.Length; i += 2) d[(string)pairs[i]] = pairs[i + 1];
            return d;
        }

        internal static Dictionary<string, object> AsObj(object o) => o as Dictionary<string, object>;
        internal static List<object> AsArr(object o) => o as List<object>;

        internal static object Get(Dictionary<string, object> o, string key)
        {
            return o != null && o.TryGetValue(key, out var v) ? v : null;
        }

        internal static long Num(Dictionary<string, object> o, string key)
        {
            return Get(o, key) is double d ? (long)d : 0;
        }

        internal static Dictionary<string, object> ParseRoot(string body)
        {
            object parsed;
            try { parsed = Json.Parse(body); }
            catch (JsonParseException e) { throw new LlmCallException("응답이 JSON 이 아니다: " + e.Message); }
            var root = parsed as Dictionary<string, object>;
            if (root == null) throw new LlmCallException("응답 최상위가 객체가 아니다");
            return root;
        }

        internal static void ThrowIfError(Dictionary<string, object> root)
        {
            var err = Get(root, "error");
            if (err == null) return;
            var eo = AsObj(err);
            var msg = Get(eo, "message") as string ?? (err as string) ?? "알 수 없는 오류";
            throw new LlmCallException("API 오류: " + msg);
        }
    }

    // ---------------------------------------------------------------- Claude

    public sealed class AnthropicAdapter : IChatAdapter
    {
        public HttpCall Build(ModelProfile p, LlmRequest r, string apiKey)
        {
            var body = Adapters.Obj(
                "model", p.Model,
                "max_tokens", (double)p.MaxOutputTokens,
                "system", r.System,
                "messages", new List<object> { Adapters.Obj("role", "user", "content", r.User) });
            if (p.Temperature.HasValue) body["temperature"] = p.Temperature.Value;
            Adapters.Merge(body, p.ExtraBody);

            var call = new HttpCall { Url = Adapters.BaseUrl(p, "https://api.anthropic.com") + "/v1/messages", Body = Json.ReSerialize(body) };
            call.Headers["x-api-key"] = apiKey;
            call.Headers["anthropic-version"] = "2023-06-01";
            return call;
        }

        public LlmResponse Parse(string responseBody)
        {
            var root = Adapters.ParseRoot(responseBody);
            Adapters.ThrowIfError(root);

            var sb = new StringBuilder();
            var content = Adapters.AsArr(Adapters.Get(root, "content"));
            if (content != null)
                foreach (var block in content)
                {
                    var b = Adapters.AsObj(block);
                    if (Adapters.Get(b, "type") as string == "text" && Adapters.Get(b, "text") is string t) sb.Append(t);
                }

            var u = Adapters.AsObj(Adapters.Get(root, "usage"));
            var input = Adapters.Num(u, "input_tokens") + Adapters.Num(u, "cache_creation_input_tokens") + Adapters.Num(u, "cache_read_input_tokens");
            return new LlmResponse { Text = sb.ToString(), InputTokens = (int)input, OutputTokens = (int)Adapters.Num(u, "output_tokens") };
        }
    }

    // ---------------------------------------------------------------- Gemini

    public sealed class GeminiAdapter : IChatAdapter
    {
        public HttpCall Build(ModelProfile p, LlmRequest r, string apiKey)
        {
            var gen = Adapters.Obj("maxOutputTokens", (double)p.MaxOutputTokens);
            if (p.JsonMode == "json") gen["responseMimeType"] = "application/json";
            if (p.Temperature.HasValue) gen["temperature"] = p.Temperature.Value;

            var body = Adapters.Obj(
                "systemInstruction", Adapters.Obj("parts", new List<object> { Adapters.Obj("text", r.System) }),
                "contents", new List<object> { Adapters.Obj("role", "user", "parts", new List<object> { Adapters.Obj("text", r.User) }) },
                "generationConfig", gen);
            Adapters.Merge(body, p.ExtraBody);

            var call = new HttpCall
            {
                Url = Adapters.BaseUrl(p, "https://generativelanguage.googleapis.com") + "/v1beta/models/" + p.Model + ":generateContent",
                Body = Json.ReSerialize(body),
            };
            call.Headers["x-goog-api-key"] = apiKey;
            return call;
        }

        public LlmResponse Parse(string responseBody)
        {
            var root = Adapters.ParseRoot(responseBody);
            Adapters.ThrowIfError(root);

            var sb = new StringBuilder();
            var cands = Adapters.AsArr(Adapters.Get(root, "candidates"));
            if (cands != null && cands.Count > 0)
            {
                var content = Adapters.AsObj(Adapters.Get(Adapters.AsObj(cands[0]), "content"));
                var parts = Adapters.AsArr(Adapters.Get(content, "parts"));
                if (parts != null)
                    foreach (var part in parts)
                    {
                        var po = Adapters.AsObj(part);
                        if (Adapters.Get(po, "thought") is bool th && th) continue;      // 생각 요약은 본문이 아니다
                        if (Adapters.Get(po, "text") is string t) sb.Append(t);
                    }
            }

            var u = Adapters.AsObj(Adapters.Get(root, "usageMetadata"));
            // 생각 토큰도 출력 요금으로 청구되므로 더한다.
            var output = Adapters.Num(u, "candidatesTokenCount") + Adapters.Num(u, "thoughtsTokenCount");
            return new LlmResponse { Text = sb.ToString(), InputTokens = (int)Adapters.Num(u, "promptTokenCount"), OutputTokens = (int)output };
        }
    }

    // ---------------------------------------------------------------- 채팅 형식(DeepSeek, 로컬/커스텀)

    public sealed class ChatAdapter : IChatAdapter
    {
        public HttpCall Build(ModelProfile p, LlmRequest r, string apiKey)
        {
            var fallback = p.Provider == "deepseek" ? "https://api.deepseek.com" : "";
            var body = Adapters.Obj(
                "model", p.Model,
                "messages", new List<object>
                {
                    Adapters.Obj("role", "system", "content", r.System),
                    Adapters.Obj("role", "user", "content", r.User),
                },
                "max_tokens", (double)p.MaxOutputTokens);
            if (!string.IsNullOrEmpty(r.JsonSchema))   // 파이프라인은 구조화 출력을 켰을 때만 스키마를 넣는다
                body["response_format"] = Adapters.Obj("type", "json_schema",
                    "json_schema", Adapters.Obj("name", "output", "strict", true, "schema", Json.Parse(r.JsonSchema)));
            else if (p.JsonMode == "json") body["response_format"] = Adapters.Obj("type", "json_object");
            if (p.Temperature.HasValue) body["temperature"] = p.Temperature.Value;
            Adapters.Merge(body, p.ExtraBody);
            if (r.Temperature.HasValue) body["temperature"] = r.Temperature.Value;   // 재시도 온도가 프로필 값보다 우선

            var call = new HttpCall { Url = Adapters.BaseUrl(p, fallback) + "/chat/completions", Body = Json.ReSerialize(body) };
            if (!string.IsNullOrEmpty(apiKey)) call.Headers["Authorization"] = "Bearer " + apiKey;
            return call;
        }

        public LlmResponse Parse(string responseBody)
        {
            var root = Adapters.ParseRoot(responseBody);
            Adapters.ThrowIfError(root);

            var text = "";
            var choices = Adapters.AsArr(Adapters.Get(root, "choices"));
            if (choices != null && choices.Count > 0)
            {
                var msg = Adapters.AsObj(Adapters.Get(Adapters.AsObj(choices[0]), "message"));
                text = Adapters.Get(msg, "content") as string ?? "";
            }

            var u = Adapters.AsObj(Adapters.Get(root, "usage"));
            return new LlmResponse { Text = text, InputTokens = (int)Adapters.Num(u, "prompt_tokens"), OutputTokens = (int)Adapters.Num(u, "completion_tokens") };
        }
    }
}
