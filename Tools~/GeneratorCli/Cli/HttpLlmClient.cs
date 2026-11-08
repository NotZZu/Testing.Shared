using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace Testing.Shared.Generator.Cli
{
    public sealed class LlmCallException : Exception
    {
        public LlmCallException(string message) : base(message) { }
    }

    public sealed class BudgetExceededException : Exception
    {
        public BudgetExceededException(string message) : base(message) { }
    }

    public sealed class CallRecord
    {
        public string Profile;
        public string Stage;
        public string RequirementId;
        public int Attempt;
        public long InputTokens;
        public long OutputTokens;
        public bool TokensEstimated;
        public double Krw;
        public long Millis;
        public int NetworkRetries;
    }

    /// <summary>한 번의 실행에서 쓴 돈을 센다. 예산을 넘길 것 같으면 호출 전에 멈춘다.</summary>
    public sealed class RunLedger
    {
        public double BudgetKrw = double.MaxValue;
        public double SpentKrw;
        public List<CallRecord> Records = new List<CallRecord>();

        public void Check(double nextKrw)
        {
            if (SpentKrw + nextKrw > BudgetKrw)
                throw new BudgetExceededException("예산 상한 " + BudgetKrw.ToString("N0", CultureInfo.InvariantCulture) + "원을 넘을 것 같아 멈춘다(지금까지 "
                    + SpentKrw.ToString("N0", CultureInfo.InvariantCulture) + "원)");
        }

        public void Add(CallRecord r)
        {
            Records.Add(r);
            SpentKrw += r.Krw;
        }
    }

    /// <summary>프로필 하나에 대한 ILlmClient. 네트워크 재시도, 예산 확인, 기록을 맡는다.</summary>
    public sealed class HttpLlmClient : ILlmClient, IDisposable
    {
        private readonly ModelProfile _profile;
        private readonly ModelConfig _config;
        private readonly string _apiKey;
        private readonly HttpClient _http;
        private readonly RunLedger _ledger;
        private readonly string _rawDir;
        private readonly Action<TimeSpan> _sleep;
        private readonly IChatAdapter _adapter;

        public HttpLlmClient(ModelProfile profile, ModelConfig config, string apiKey, HttpMessageHandler handler,
            RunLedger ledger, string rawDir, Action<TimeSpan> sleep)
        {
            _profile = profile;
            _config = config;
            _apiKey = apiKey ?? "";
            _ledger = ledger;
            _rawDir = rawDir;
            _sleep = sleep ?? (t => System.Threading.Thread.Sleep(t));
            _adapter = Adapters.For(profile);
            _http = new HttpClient(handler ?? new HttpClientHandler()) { Timeout = TimeSpan.FromSeconds(config.TimeoutSeconds) };
        }

        public LlmResponse Complete(LlmRequest request)
        {
            var call = _adapter.Build(_profile, request, _apiKey);
            foreach (var kv in _profile.Headers) call.Headers[kv.Key] = kv.Value;

            // 보내기 전에 입력 비용만으로도 예산을 넘는지 본다.
            var estIn = TokenEstimator.Estimate(request.System) + TokenEstimator.Estimate(request.User);
            _ledger.Check(_config.Krw(_profile, estIn, 0));

            var sw = Stopwatch.StartNew();
            var retries = 0;
            string body = null;
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    using (var msg = new HttpRequestMessage(HttpMethod.Post, call.Url))
                    {
                        msg.Content = new StringContent(call.Body, Encoding.UTF8, "application/json");
                        foreach (var h in call.Headers) msg.Headers.TryAddWithoutValidation(h.Key, h.Value);

                        using (var resp = _http.SendAsync(msg).GetAwaiter().GetResult())
                        {
                            body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                            var code = (int)resp.StatusCode;
                            if (resp.IsSuccessStatusCode) break;

                            if (IsRetryable(code) && attempt < _config.NetworkRetries)
                            {
                                retries++;
                                _sleep(Backoff(attempt));
                                continue;
                            }

                            throw new LlmCallException("HTTP " + code + " " + Scrub(Shorten(body)));
                        }
                    }
                }
                catch (Exception e) when ((e is HttpRequestException || e is TaskCanceledException) && attempt < _config.NetworkRetries)
                {
                    retries++;
                    _sleep(Backoff(attempt));
                }
                catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException)
                {
                    throw new LlmCallException("연결 실패: " + Scrub(e.Message));
                }
            }

            LlmResponse parsed;
            try
            {
                parsed = _adapter.Parse(body);
            }
            catch (LlmCallException e)
            {
                throw new LlmCallException(Scrub(e.Message));
            }

            var estimated = parsed.InputTokens == 0 && parsed.OutputTokens == 0;
            if (estimated)
            {
                parsed.InputTokens = (int)estIn;
                parsed.OutputTokens = (int)TokenEstimator.Estimate(parsed.Text);
            }

            sw.Stop();
            var record = new CallRecord
            {
                Profile = _profile.Name, Stage = request.Stage, RequirementId = request.RequirementId, Attempt = request.Attempt,
                InputTokens = parsed.InputTokens, OutputTokens = parsed.OutputTokens, TokensEstimated = estimated,
                Krw = _config.Krw(_profile, parsed.InputTokens, parsed.OutputTokens), Millis = sw.ElapsedMilliseconds, NetworkRetries = retries,
            };
            _ledger.Add(record);
            SaveRaw(request, call, body);
            return parsed;
        }

        public void Dispose() => _http.Dispose();

        private static bool IsRetryable(int code) => code == 408 || code == 429 || (code >= 500 && code <= 599);

        private static TimeSpan Backoff(int attempt) => TimeSpan.FromSeconds(Math.Min(20, Math.Pow(2, attempt + 1)));

        private static string Shorten(string s) => s == null ? "" : (s.Length <= 400 ? s : s.Substring(0, 400) + "…");

        /// <summary>오류 문구나 저장물에 키가 섞여 나가지 않게 한다.</summary>
        private string Scrub(string s)
        {
            if (string.IsNullOrEmpty(s) || string.IsNullOrEmpty(_apiKey)) return s;
            return s.Replace(_apiKey, "***");
        }

        private void SaveRaw(LlmRequest request, HttpCall call, string response)
        {
            if (string.IsNullOrEmpty(_rawDir)) return;
            Directory.CreateDirectory(_rawDir);
            var stem = Sanitize(request.RequirementId) + "." + request.Stage + "." + request.Attempt;
            // 요청 본문에는 키가 없다(키는 헤더에만 있다). 헤더는 저장하지 않는다.
            File.WriteAllText(Path.Combine(_rawDir, stem + ".request.json"), call.Body, new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(_rawDir, stem + ".response.json"), Scrub(response), new UTF8Encoding(false));
        }

        private static string Sanitize(string s)
        {
            var sb = new StringBuilder();
            foreach (var c in s ?? "") sb.Append(char.IsLetterOrDigit(c) || c == '-' ? c : '_');
            return sb.ToString();
        }
    }
}
