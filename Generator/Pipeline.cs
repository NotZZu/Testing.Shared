using System;
using System.Collections.Generic;
using System.Text;

namespace Testing.Shared.Generator
{
    public sealed class LlmRequest
    {
        public string System;
        public string User;
        public string Stage;          // "design" | "plan"
        public string RequirementId;
        public int Attempt;           // 0 부터
    }

    public sealed class LlmResponse
    {
        public string Text;
        public int InputTokens;
        public int OutputTokens;
    }

    /// <summary>
    /// 모델 호출 추상화. 실제 구현(API, 로컬 서버)은 CLI 쪽에 두고, 이 모듈은 인터페이스만 안다.
    /// 구현은 네트워크 오류(429, 5xx)의 재시도를 자체적으로 처리하고, 끝내 실패하면 예외를 던진다.
    /// </summary>
    public interface ILlmClient
    {
        LlmResponse Complete(LlmRequest request);
    }

    public sealed class StageReport
    {
        public string Stage;
        public int Attempts;
        public bool Ok;
        public int InputTokens;
        public int OutputTokens;
        public string Json;                    // 통과한 응답의 JSON 본문
        public List<string> Feedbacks = new List<string>();   // 시도마다 검증이 돌려준 문제(통과하면 비어 있음)
    }

    public sealed class RequirementResult
    {
        public string RequirementId;
        public TcDesign Design;
        public ExecPlan Plan;
        public StageReport Design1 = new StageReport { Stage = "design" };
        public StageReport Plan2 = new StageReport { Stage = "plan" };
    }

    public sealed class PipelineOptions
    {
        /// <summary>서식·검증 위반 시 다시 받는 최대 횟수(첫 시도 제외). 네트워크 재시도와는 별개다.</summary>
        public int MaxRetries = 2;
    }

    /// <summary>요구사항 1건을 1단계(TC 설계) → 2단계(실행 계획)로 처리한다.</summary>
    public static class GenerationPipeline
    {
        public static RequirementResult Run(ILlmClient client, RequirementInput req, ApiCatalog catalog,
            IList<string> targetClasses, bool designOnly, PipelineOptions options)
        {
            var result = new RequirementResult { RequirementId = req.Id };

            // 1단계
            TcDesign design = null;
            var feedback = (string)null;
            for (var attempt = 0; attempt <= options.MaxRetries; attempt++)
            {
                var prompt = PromptBuilder.BuildStage1(req, feedback);
                var response = Call(client, prompt, "design", req.Id, attempt, result.Design1);

                var vr = ParseAndValidate(response.Text, out var json, parsed =>
                    TcDesignValidator.Validate(parsed, req.Id, req.Stage1Corpus, out design));

                if (vr.IsValid)
                {
                    result.Design1.Ok = true;
                    result.Design1.Json = json;
                    result.Design = design;
                    break;
                }

                feedback = vr.ToFeedback();
                result.Design1.Feedbacks.Add(feedback);
            }

            if (!result.Design1.Ok || designOnly || targetClasses == null || targetClasses.Count == 0) return result;

            // 2단계: 근거 문구는 요구사항 표 또는 1단계에서 이미 확인된 문구에서만 인용할 수 있다.
            var corpus2 = new StringBuilder(req.RowText);
            foreach (var tc in design.TestCases) corpus2.Append('\n').Append(tc.EvidenceQuote);
            var catalogText = catalog.ToPromptText(targetClasses);
            if (!ContainsClass(catalogText, "FakeIntentSource") && NeedsFakeInput(targetClasses))
                catalogText += catalog.ToPromptText(new[] { "FakeIntentSource" });

            feedback = null;
            for (var attempt = 0; attempt <= options.MaxRetries; attempt++)
            {
                var prompt = PromptBuilder.BuildStage2(req, result.Design1.Json, catalogText, feedback);
                var response = Call(client, prompt, "plan", req.Id, attempt, result.Plan2);

                ExecPlan plan = null;
                var vr = ParseAndValidate(response.Text, out var json, parsed =>
                    ExecPlanValidator.Validate(parsed, req.Id, design.TestCases.Count, catalog, corpus2.ToString(), out plan));

                if (vr.IsValid)
                {
                    result.Plan2.Ok = true;
                    result.Plan2.Json = json;
                    result.Plan = plan;
                    break;
                }

                feedback = vr.ToFeedback();
                result.Plan2.Feedbacks.Add(feedback);
            }

            return result;
        }

        private static LlmResponse Call(ILlmClient client, PromptBuilder.Prompt prompt, string stage, string id, int attempt, StageReport report)
        {
            var response = client.Complete(new LlmRequest
            {
                System = prompt.System, User = prompt.User, Stage = stage, RequirementId = id, Attempt = attempt,
            });

            report.Attempts++;
            report.InputTokens += response.InputTokens;
            report.OutputTokens += response.OutputTokens;
            return response;
        }

        private static ValidationResult ParseAndValidate(string text, out string json, Func<object, ValidationResult> validate)
        {
            json = Json.ExtractObject(text);
            var vr = new ValidationResult();
            if (json == null)
            {
                vr.Add("$", "JSON 객체를 찾을 수 없다. 설명 없이 JSON 객체 하나만 출력해야 한다");
                return vr;
            }

            object parsed;
            try
            {
                parsed = Json.Parse(json);
            }
            catch (JsonParseException e)
            {
                vr.Add("$", "JSON 문법 오류: " + e.Message);
                return vr;
            }

            return validate(parsed);
        }

        private static bool ContainsClass(string catalogText, string name) => catalogText.Contains("## " + name + " ");

        private static bool NeedsFakeInput(IList<string> targetClasses)
        {
            foreach (var c in targetClasses)
                if (c == "PlayerDropThrow" || c == "PlayerInteraction" || c == "PlayerCharacter") return true;
            return false;
        }
    }
}
