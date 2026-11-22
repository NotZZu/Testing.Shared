# Triage 분류 검증기

CI 실패 시험을 LLM 으로 분류한 결과(JSON)를 형식과 사실 관계로 검증하는 순수 C# 모듈이다. Jira 에 접속하지 않으며 Unity 엔진을 참조하지 않는다. 설계는 `Triage_설계서.docx` 5장을 따른다.

## 구성

| 파일 | 역할 |
|---|---|
| `Triage/TriageResult.cs` | 분류 결과 모델(`TriageResult`, `IssueDraft`)과 검증 입력(`TriageContext`) |
| `Triage/TriageValidator.cs` | `TriageValidator.Validate(json, context, out result)` |
| `Triage/FailureInput.cs` | 실패 시험 1건의 입력 묶음(`FailureInput`)과 추출 결과(`FailureExtraction`). `Corpus` 가 프롬프트 본문이자 근거 인용 검사 기준 |
| `Triage/FailureExtractor.cs` | `FailureExtractor.Extract(xml, knownDefectKeys)`: NUnit3 결과 XML 에서 실패만 추출 |
| `Triage/DuplicateLookup.cs` | 중복 확인 JQL 생성(`DuplicateQueries`), Jira 검색 응답 읽기(`JiraSearchParser`), 단계별 조회(`DuplicateLookup`) |
| `Triage/ReviewReport.cs` | 분류 결과와 중복 후보를 검토용 Markdown 으로 만드는 `ReviewReport.Render` |
| `Triage/TriagePrompt.cs` | 분류 프롬프트(`TriagePrompt.Build`). 실패 입력, 허용 요구사항 ID, 중복 후보, 직전 검증 오류를 한 묶음으로 만듦 |
| `Triage/TriageRunner.cs` | 모델 호출과 검증을 최대 3회 반복하는 `TriageRunner.Classify`. 모델은 `ITriageModel` 로 주입 |
| `Triage/TriagePipeline.cs` | 결과 XML 에서 Jira 반영까지 잇는 `TriagePipeline.Run`. Jira 는 `IJiraGateway` 로 주입 |
| `Tools~/TriageCli/` | 위를 실행하는 명령줄 도구. Jira REST 클라이언트(`JiraClient`)와 모델 호출(생성기 CLI 의 `HttpLlmClient`)을 연결 |
| `Triage/TriageJson.cs`, `TriageValidation.cs` | 생성기 모듈 `Json.cs`, `Validation.cs` 의 사본(모듈끼리 직접 참조하지 않기 위함) |
| `Tests/TriageTests.cs`, `FailureExtractorTests.cs`, `DuplicateAndReportTests.cs` | 단위 시험 15건(검증기), 7건(변환기), 10건(중복 조회와 보고서) |

시험은 Unity EditMode 시험(`Tests/`)에 두어 CI 의 헤드리스 Unity 에서 실제 NUnit 으로 돌아간다. `Testing.Shared.Tests.asmdef` 가 `Testing.Shared.Triage` 를 참조한다.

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

## 실패 입력 묶음 변환기

| 항목 | 내용 |
|---|---|
| 입력 | Unity Test Framework 가 쓰는 NUnit3 결과 XML, 알려진 결함 키(TC ID 또는 시험 전체 이름, 대소문자 무시) |
| 추출 대상 | `result` 가 `Failed` 로 시작하는 test-case. 통과와 건너뜀은 개수만 셈 |
| 알려진 결함 | 목록에 맞는 실패는 `KnownDefects` 로 따로 두고 분류 대상(`Failures`)에서 뺌 |
| 채우는 값 | 시험 전체 이름, 어셈블리, TC, Category, 요구사항 ID(`FR_ORDER_006` 을 `FR-ORDER-006` 으로 되돌림), 실패 메시지, 스택, 출력 |
| 길이 제한 | 메시지, 스택, 출력 각각 4000자까지, 넘으면 잘라 `Truncated` 표시 |
| 검증기 연결 | `FailureInput.ToContext(candidateKeys)` 로 `TriageContext` 를 만듦. 후보 키는 JQL 조회 뒤에 채움 |
| 오류 | 빈 문자열, XML 아님, test-run 아님이면 `TriageInputException` |

## 중복 조회와 검토 보고서

| 항목 | 내용 |
|---|---|
| 조회 단계 | 1차 요구사항 ID 라벨의 미해결 이슈, 2차 시험 이름이 언급된 최근 180일 이슈, 3차 실패 메시지 핵심어가 같은 최근 180일 이슈 |
| 중단 규칙 | 앞 단계에서 후보가 1건 이상 나오면 다음 단계는 조회하지 않음. 후보는 최대 10건 |
| 안전장치 | 모든 JQL 에 프로젝트 조건 포함, 프로젝트 키는 영문, 숫자, 밑줄만 허용, 텍스트 검색어의 특수문자는 공백으로 치환 |
| Jira 접속 | 모듈은 접속하지 않음. 호출하는 쪽이 JQL 을 받아 검색 응답 JSON 을 돌려주는 함수를 넘김(읽기 조회만 요청) |
| 응답 읽기 | `issues[].key`, `fields.summary`, `status.name`, `labels`, `updated` 만 사용 |
| 조회 오류 | 응답이 깨지면 `LookupResult.Error` 에 사유를 담고 해당 건 조회를 멈춤 |
| 검토 보고서 | 요약 표, 분류 결과 표, 건별 상세(근거, 추정 원인, 이슈 초안, 중복 후보, 실행한 JQL), 분류 불가, 알려진 결함 |
| 확인 표시 | 확신 low, 분류 unknown, 조치 create 인 건은 "필요"로 표시하고 요약에 건수를 셈 |

## 모델 호출과 Jira 반영

| 항목 | 내용 |
|---|---|
| 분류 호출 | `TriageRunner.Classify` 가 모델 응답에서 JSON 을 꺼내(코드 펜스 허용) 검증기에 통과시킴. 실패하면 검증 오류를 프롬프트에 붙여 다시 호출, 최대 3회 |
| 3회 실패 | 분류 불가로 두고 사유를 보고서에 남김. Jira 에는 아무것도 쓰지 않음 |
| 기본 동작 | Jira 읽기 조회와 분류만 함. `Create` 를 켜야만 쓰기 호출이 일어남 |
| 반영 규칙 | 조치 `skip` 은 아무것도 안 함, 확신 `low` 와 중복 조회 실패는 보류, `comment` 는 중복 이슈에 코멘트, `create` 는 새 이슈 생성 |
| 이중 생성 방지 | 시험 이름 해시 라벨 `triage-xxxxxxxx` 로 먼저 조회하고, 있으면 만들지 않고 `duplicate` 로 기록 |
| 생성 내용 | 이슈 유형은 초안의 유형을 쓰되 프로젝트에 없으면 Bug, Task 순으로 대신하고 그것도 없으면 첫 유형. 한글 이름(버그, 작업, 스토리, 에픽)도 같은 유형으로 봄. 상위 이슈가 필요한 하위 작업 유형은 후보에서 뺌. 라벨은 초안 라벨, `auto-triage`, 요구사항 ID, 이중 생성 방지 라벨 |
| 설명 | 초안 설명, 시험 이름, TC, 요구사항, 근거 인용, 추정 원인, 중복 후보, 끝에 자동 분류 안내(분류, 확신, 모델, 실행 주소, 사람 검토 필요) |
| 실패 처리 | 건별로 Jira 오류를 `error` 로 기록하고 다음 건을 계속 처리 |
| 시험 | `Tests/TriageRunnerTests.cs`(7건), `Tests/TriagePipelineTests.cs`(14건). Jira 와 모델은 가짜로 대체 |

## 명령줄 도구

`Tools~/TriageCli` 는 net8 콘솔 프로그램이다. 모듈 소스를 그대로 컴파일하며 복사본이 없다.

| 인자 | 내용 |
|---|---|
| `--xml` | NUnit3 결과 XML |
| `--models`, `--profile` | 생성기와 같은 `models.json` 과 프로필 이름 |
| `--project`, `--jira-url` | Jira 프로젝트 키와 사이트 주소 |
| `--known` | 알려진 결함 목록 파일(`TC \| 사유 \| 티켓` 형식, 첫 칸만 사용) |
| `--budget-krw` | 예산 상한(원). 넘을 것 같으면 호출 전에 멈춤 |
| `--limit` | 분류할 실패 건수 상한(기본 20) |
| `--create true` | Jira 에 반영. 없으면 조회와 분류만 함 |
| `--out` | 결과 폴더. `review.md`, `classification.json`, `jira.json` 을 씀 |

환경 변수는 `JIRA_EMAIL`, `JIRA_API_TOKEN`, 프로필의 `apiKeyEnv` 이다. 값은 파일, 로그, 출력 어디에도 쓰지 않는다.

## 다음 단계

설계서 10장 4순위: 알려진 결함 2건(ROUND-008, ROUND-014)으로 분류 정확도 확인. 이 두 건은 파이프라인이 직접 Jira 이슈를 만드는지부터 확인한다.
