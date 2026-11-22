using System.Collections.Generic;
using System.Text;

namespace Testing.Shared.Triage
{
    /// <summary>모델에 보낼 지시와 본문. system 은 고정 지시, user 는 실패 1건의 입력 묶음과 중복 후보다.</summary>
    public sealed class TriagePromptText
    {
        public string System;
        public string User;
    }

    public static class TriagePrompt
    {
        public const string SystemText =
@"너는 게임 시험 자동화 프로젝트의 실패 분류 보조다. 실패한 시험 1건의 정보와 Jira 에서 찾은 중복 후보를 받아 분류 JSON 하나만 낸다.

규칙
- 출력은 JSON 객체 하나뿐이다. 설명 문장, 코드 펜스를 붙이지 않는다.
- 정해진 키만 쓴다: testName, requirementIds, category, confidence, summary, evidence, suspectedCause, duplicateOf, action, issueDraft(action 이 create 일 때만).
- testName 은 입력의 [시험] 값을 글자 그대로 쓴다.
- requirementIds 는 입력에 안내된 요구사항 ID 중에서만 고른다. 없으면 빈 배열.
- category 는 defect(게임 코드 결함 후보), test_error(시험 자체의 오류), environment(환경 문제), flaky(간헐 실패), known(이미 Jira 에 있는 같은 문제), unknown(판단 불가) 중 하나다.
- confidence 는 high, medium, low 중 하나다. 근거가 약하면 low 로 낮춘다.
- summary 는 이슈 제목으로 쓸 한 줄(120자 이하)이다.
- evidence 는 판단 근거로 쓴 문구를 입력 본문에서 글자 그대로 옮긴 인용 목록이다. 본문에 없는 문구를 지어내지 않는다. category 가 defect 이면 1개 이상 필요하다.
- suspectedCause 는 추정 원인이다. 단정하지 말고 추정임을 밝힌다.
- duplicateOf 는 중복 후보 목록에 있는 이슈 키 중에서만 고른다. 후보에 없는 키를 쓰지 않는다. 같은 문제의 이슈가 없으면 빈 배열.
- action 은 create(새 이슈 제안), comment(기존 이슈에 코멘트 제안), skip(조치 없음) 중 하나다. 같은 문제의 기존 이슈가 있으면 create 를 쓰지 말고 comment 나 skip 으로 하고 duplicateOf 에 그 키를 넣는다. comment 는 duplicateOf 가 비어 있으면 안 된다.
- issueDraft 는 action 이 create 일 때만 넣는다: issueType(예: Bug), priority(예: High, Medium, Low), labels(공백 없는 문자열 배열), description(재현 상황, 실제 결과, 기대 결과, 추정 원인을 담은 평문 설명. h3. 나 # 같은 서식 기호는 쓰지 않는다).
- 한국어로 쓴다.";

        public static TriagePromptText Build(FailureInput failure, IList<JiraCandidate> candidates, string feedback = null)
        {
            var sb = new StringBuilder();
            sb.Append("## 실패 입력\n").Append(failure.Corpus).Append('\n');

            sb.Append("## 허용 요구사항 ID\n");
            sb.Append(failure.RequirementIds.Count == 0 ? "(없음)" : string.Join(", ", failure.RequirementIds)).Append("\n\n");

            sb.Append("## 중복 후보(Jira)\n");
            if (candidates == null || candidates.Count == 0) sb.Append("(없음)\n");
            else
            {
                foreach (var c in candidates)
                {
                    sb.Append("- ").Append(c.Key).Append(" | ").Append(c.Summary).Append(" | 상태 ").Append(c.Status)
                      .Append(" | 수정 ").Append(c.Updated).Append(" | ").Append(c.Stage).Append("차 조회\n");
                }
            }

            sb.Append("\n위 정보로 분류 JSON 하나를 내라.\n");
            if (!string.IsNullOrEmpty(feedback))
                sb.Append("\n## 직전 출력의 검증 오류\n").Append(feedback).Append("오류를 고친 JSON 전체를 다시 내라.\n");

            return new TriagePromptText { System = SystemText, User = sb.ToString() };
        }
    }
}
