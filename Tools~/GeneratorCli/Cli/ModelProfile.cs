using System;
using System.Collections.Generic;
using System.Globalization;

namespace Testing.Shared.Generator.Cli
{
    /// <summary>모델 하나를 부르는 방법. 공급업체(API)와 로컬/커스텀 두 종류가 있다.</summary>
    public sealed class ModelProfile
    {
        public string Name;
        public string Kind;                 // api | local
        public string Provider;             // claude | gemini | deepseek (Kind == api)
        public string Model;
        public string BaseUrl;              // 비우면 공급업체 기본 주소
        public string ApiKeyEnv;            // 키를 담은 환경 변수 이름(값은 어디에도 쓰지 않는다)
        public Dictionary<string, string> Headers = new Dictionary<string, string>();
        public string JsonMode = "none";    // json | none
        public int MaxOutputTokens = 8192;
        public double? Temperature;         // 비우면 요청에 넣지 않는다
        public bool Structured;             // 서버가 JSON 스키마 강제(response_format json_schema)를 지원하면 true
        public string PriceCurrency = "USD";
        public double PriceInPerM;
        public double PriceOutPerM;
        public bool PriceKnown;
        public Dictionary<string, object> ExtraBody = new Dictionary<string, object>();

        public bool IsLocal => Kind == "local";

        /// <summary>내부 요청 형식. 사용자에게는 보이지 않는다.</summary>
        public string Format
        {
            get
            {
                if (IsLocal) return "chat";
                if (Provider == "claude") return "anthropic";
                if (Provider == "gemini") return "gemini";
                return "chat";
            }
        }

        /// <summary>화면에 보이는 종류 이름. 로컬은 서버 종류와 상관없이 local 로만 표기한다.</summary>
        public string Label => IsLocal ? "local" : Provider;
    }

    public sealed class ModelConfig
    {
        public Dictionary<string, double> Fx = new Dictionary<string, double>();   // 통화 -> 원
        public int TimeoutSeconds = 180;
        public int NetworkRetries = 3;
        public List<ModelProfile> Profiles = new List<ModelProfile>();

        public ModelProfile Find(string name)
        {
            foreach (var p in Profiles) if (p.Name == name) return p;
            return null;
        }

        /// <summary>토큰 수로 원화 비용을 구한다. 단가를 모르면 0.</summary>
        public double Krw(ModelProfile p, long inputTokens, long outputTokens)
        {
            if (p == null || !p.PriceKnown) return 0;
            if (!Fx.TryGetValue(p.PriceCurrency, out var rate)) return 0;
            return (inputTokens * p.PriceInPerM + outputTokens * p.PriceOutPerM) / 1e6 * rate;
        }

        public static ModelConfig Load(string jsonText, out ValidationResult result)
        {
            result = new ValidationResult();
            var cfg = new ModelConfig();

            object parsed;
            try { parsed = Json.Parse(jsonText); }
            catch (JsonParseException e) { result.Add("$", "models.json 문법 오류: " + e.Message); return null; }

            var root = parsed as Dictionary<string, object>;
            if (root == null) { result.Add("$", "최상위가 객체여야 한다"); return null; }

            if (root.TryGetValue("fx", out var fx) && fx is Dictionary<string, object> fxo)
                foreach (var kv in fxo) if (kv.Value is double d) cfg.Fx[kv.Key] = d;

            if (root.TryGetValue("timeoutSeconds", out var to) && to is double t) cfg.TimeoutSeconds = (int)t;
            if (root.TryGetValue("networkRetries", out var nr) && nr is double n) cfg.NetworkRetries = (int)n;

            var profiles = root.TryGetValue("profiles", out var pr) ? pr as Dictionary<string, object> : null;
            if (profiles == null) { result.Add("profiles", "profiles 객체가 필요하다"); return null; }

            foreach (var kv in profiles)
            {
                var path = "profiles." + kv.Key;
                var o = kv.Value as Dictionary<string, object>;
                if (o == null) { result.Add(path, "객체여야 한다"); continue; }

                var p = new ModelProfile { Name = kv.Key, Kind = Str(o, "kind"), Provider = Str(o, "provider"), Model = Str(o, "model"),
                    BaseUrl = Str(o, "baseUrl"), ApiKeyEnv = Str(o, "apiKeyEnv") };

                if (o.TryGetValue("headers", out var h) && h is Dictionary<string, object> ho)
                    foreach (var hv in ho) if (hv.Value is string s) p.Headers[hv.Key] = s;
                if (Str(o, "jsonMode") != null) p.JsonMode = Str(o, "jsonMode");
                if (o.TryGetValue("maxOutputTokens", out var mo) && mo is double m) p.MaxOutputTokens = (int)m;
                if (o.TryGetValue("temperature", out var te) && te is double tv) p.Temperature = tv;
                if (o.TryGetValue("structured", out var su) && su is bool sb) p.Structured = sb;
                if (o.TryGetValue("extraBody", out var eb) && eb is Dictionary<string, object> ebo) p.ExtraBody = ebo;

                if (o.TryGetValue("price", out var pv) && pv is Dictionary<string, object> po)
                {
                    p.PriceCurrency = Str(po, "currency") ?? "USD";
                    if (po.TryGetValue("inputPerM", out var pi) && pi is double pid && po.TryGetValue("outputPerM", out var pu) && pu is double pud)
                    {
                        p.PriceInPerM = pid; p.PriceOutPerM = pud; p.PriceKnown = true;
                        if (!cfg.Fx.ContainsKey(p.PriceCurrency)) result.Add(path + ".price.currency", "fx 에 환율이 없는 통화: " + p.PriceCurrency);
                    }
                }

                if (p.Kind != "api" && p.Kind != "local") result.Add(path + ".kind", "api 또는 local 이어야 한다");
                if (string.IsNullOrEmpty(p.Model)) result.Add(path + ".model", "모델 이름이 필요하다");
                if (p.Kind == "api")
                {
                    if (p.Provider != "claude" && p.Provider != "gemini" && p.Provider != "deepseek")
                        result.Add(path + ".provider", "claude, gemini, deepseek 중 하나여야 한다");
                    if (string.IsNullOrEmpty(p.ApiKeyEnv)) result.Add(path + ".apiKeyEnv", "키를 담은 환경 변수 이름이 필요하다");
                }
                if (p.Kind == "local" && string.IsNullOrEmpty(p.BaseUrl)) result.Add(path + ".baseUrl", "로컬 프로필은 주소가 필요하다");
                if (p.JsonMode != "json" && p.JsonMode != "none") result.Add(path + ".jsonMode", "json 또는 none 이어야 한다");

                cfg.Profiles.Add(p);
            }

            return result.IsValid ? cfg : null;
        }

        private static string Str(Dictionary<string, object> o, string key) => o.TryGetValue(key, out var v) ? v as string : null;
    }

    /// <summary>토큰 수를 대략 센다. 실제 호출의 사용량 값이 없을 때만 쓴다.</summary>
    public static class TokenEstimator
    {
        public static long Estimate(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int hangul = 0;
            foreach (var c in text) if (c >= 0xAC00 && c <= 0xD7A3) hangul++;
            return (long)Math.Ceiling(hangul * 1.5 + (text.Length - hangul) / 3.5);
        }
    }
}
