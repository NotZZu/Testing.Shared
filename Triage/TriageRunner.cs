using System;
using System.Collections.Generic;

namespace Testing.Shared.Triage
{
    /// <summary>모델 호출 추상화. 실제 구현(API, 로컬 서버)은 CLI 쪽에 둔다.</summary>
    public interface ITriageModel
    {
        string Complete(string system, string user);
    }

    /// <summary>실패 1건의 분류 시도 결과. Result 가 null 이면 분류 불가이고 Reason 에 사유가 있다.</summary>
    public sealed class ClassifyOutcome
    {
        public TriageResult Result;
        public string Reason = "";
        public int Attempts;
        /// <summary>통과한 응답의 JSON(또는 마지막 시도의 원문 일부).</summary>
        public string Json = "";
    }

    public static class TriageRunner
    {
        public const int DefaultMaxAttempts = 3;

        /// <summary>
        /// 모델에 분류를 시키고 검증기를 통과할 때까지 오류 설명을 붙여 다시 시킨다(최대 maxAttempts 회).
        /// 끝내 통과하지 못하면 분류 불가로 돌려준다. 호출 예외(네트워크, 예산)는 그대로 올린다.
        /// </summary>
        public static ClassifyOutcome Classify(FailureInput failure, IList<JiraCandidate> candidates, ITriageModel model, int maxAttempts = DefaultMaxAttempts)
        {
            if (failure == null) throw new ArgumentNullException(nameof(failure));
            if (model == null) throw new ArgumentNullException(nameof(model));

            var keys = new List<string>();
            if (candidates != null) foreach (var c in candidates) if (!keys.Contains(c.Key)) keys.Add(c.Key);
            var context = failure.ToContext(keys);

            var outcome = new ClassifyOutcome();
            string feedback = null;
            for (var attempt = 1; attempt <= maxAttempts; attempt++)
            {
                outcome.Attempts = attempt;
                var prompt = TriagePrompt.Build(failure, candidates, feedback);
                var response = model.Complete(prompt.System, prompt.User);

                var body = Json.ExtractObject(response);
                if (body == null)
                {
                    feedback = "- 응답에 JSON 객체가 없다.\n";
                    outcome.Reason = "JSON 객체 없음";
                    outcome.Json = Shorten(response);
                    continue;
                }

                object parsed;
                try { parsed = Json.Parse(body); }
                catch (JsonParseException e)
                {
                    feedback = "- JSON 문법 오류: " + e.Message + "\n";
                    outcome.Reason = "JSON 문법 오류";
                    outcome.Json = Shorten(body);
                    continue;
                }

                var check = TriageValidator.Validate(parsed, context, out var result);
                if (check.IsValid)
                {
                    outcome.Result = result;
                    outcome.Reason = "";
                    outcome.Json = Json.ReSerialize(parsed);
                    return outcome;
                }

                feedback = check.ToFeedback();
                outcome.Reason = "형식 검증 실패: " + check.Issues[0];
                outcome.Json = Shorten(body);
            }

            outcome.Reason = maxAttempts + "회 시도 뒤에도 통과하지 못함. 마지막 사유: " + outcome.Reason;
            return outcome;
        }

        private static string Shorten(string s) => string.IsNullOrEmpty(s) ? "" : (s.Length <= 1500 ? s : s.Substring(0, 1500) + "…");
    }
}
