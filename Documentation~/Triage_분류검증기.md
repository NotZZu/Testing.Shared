# Triage 분류 검증기

CI 실패 시험을 LLM 으로 분류한 결과(JSON)를 형식과 사실 관계로 검증하는 순수 C# 모듈이다. Jira 에 접속하지 않으며 Unity 엔진을 참조하지 않는다. 설계는 `Triage_설계서.docx` 5장을 따른다.

## 구성

| 파일 | 역할 |
|---|---|
| `Triage/TriageResult.cs` | 분류 결과 모델(`TriageResult`, `IssueDraft`)과 검증 입력(`TriageContext`) |
| `Triage/TriageValidator.cs` | `TriageValidator.Validate(json, context, out result)` |
| `Triage/TriageJson.cs`, `TriageValidation.cs` | 생성기 모듈 `Json.cs`, `Validation.cs` 의 사본(모듈끼리 직접 참조하지 않기 위함) |
| `Tools~/GeneratorCli.Tests/Tests/TriageTests.cs` | 단위 시험 15건 |

## 검증 규칙

| 구분 | 규칙 | 막는 문제 |
|---|---|---|
| 형식 | 필수 키 9개, 허용 키 외 거부, 열거형(category, confidence, action) 값 확인 | 형식 이탈 |
| 근거 | `evidence` 의 각 인용은 입력 본문에 글자 그대로 있어야 함(공백 차이는 무시) | 지어낸 인용 |
| 근거 | `category` 가 `defect` 이면 인용 1개 이상 | 근거 없는 결함 판정 |
| 중복 | `duplicateOf` 키는 JQL 조회 후보에 있는 키만 허용 | 지어낸 이슈 키 |
| 요구사항 | `requirementIds` 는 입력에 연결된 ID 만 허용 | 엉뚱한 추적 연결 |
| 조치 | `create` 와 `duplicateOf` 동시 사용 거부, `comment` 는 `duplicateOf` 필수 | 모순된 조치 |
| 초안 | `issueDraft` 는 `create` 일 때만 필수(다른 조치에서는 금지), 라벨에 공백 불가 | Jira 반영 단계 오류 |

`TriageResult.NeedsHumanReview` 는 확신이 `low` 이거나, 분류가 `unknown` 이거나, 조치가 `create` 이면 참이다. 검토 보고서에서 우선 확인할 건을 가리는 데 쓴다.

## 다음 단계

설계서 10장 2순위: NUnit XML 에서 실패 입력 묶음(`TriageContext`)을 만드는 변환기.
