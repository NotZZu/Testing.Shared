# CI 설정 (GitHub Actions, GameCI + CI 전용 Unity 계정)

Testing.Shared 저장소의 CI(`.github/workflows/ci.yml`)는 푸시할 때마다 GitHub 클라우드에서 헤드리스 Unity로 자체 시험(EditMode)을 돌리고, 결과 XML을 Report CLI로 요약해 작업 요약에 붙인다.
Unity 개인 라이선스는 **이메일+비밀번호로 로그인하는 CI 전용 Unity 계정**으로 활성화한다.

## 왜 CI 전용 계정인가 (2026-11-01 시도 기록)

| 방법 | 결과 |
|---|---|
| 평소 쓰는 Unity 계정(Google 소셜 로그인)의 이메일/비밀번호 | `Invalid Credential`(143.002). 소셜 로그인 계정에는 비밀번호가 없다. |
| `.ulf` 라이선스 파일(`UNITY_LICENSE`) | `Code 400 ... TimeStamp validation failed`. Unity 6000.3.x에서 서버가 거부한다. game-ci/unity-test-runner 이슈 #336과 같은 증상이며 미해결이다. |
| 내 PC를 실행기로(self-hosted) | 설계해 커밋했다가 폐기했다(커밋 5ac1e8d). 기록은 git 이력에 있다. |

그래서 비밀번호가 있는 별도 Unity ID를 만들어 계정 방식으로 활성화한다. 같은 방식(계정만으로 개인 라이선스 활성화, `unity-test-runner` 4.4.0 이상)이 다른 프로젝트에서 성공한 사례가 있다.

## 1. CI 전용 Unity 계정 만들기

1. https://id.unity.com 에서 **이메일과 비밀번호로** 새 계정을 만든다. "Google로 계속하기" 같은 소셜 로그인 버튼은 쓰지 않는다.
2. 이메일은 기존 Unity 계정과 달라야 한다. Gmail이면 `이름+ci@gmail.com` 형태의 별칭을 쓸 수 있다. 다만 Unity가 이 형태를 받아 주는지는 확인하지 못했다.
3. 인증 메일의 링크를 눌러 이메일을 인증한다.
4. 이 계정의 **2단계 인증은 켜지 않는다.** 서버 화면이 없는 CI는 인증 코드를 입력할 수 없다.
5. Unity 약관(개인 라이선스 사용 조건, 계정 수)을 한 번 확인한다. 이 문서는 약관을 대신 판단하지 않는다.

## 2. 시크릿 등록 (사용자가 직접)

저장소 → Settings → Secrets and variables → Actions.

| 이름 | 값 |
|---|---|
| `UNITY_EMAIL` | CI 전용 계정의 이메일 |
| `UNITY_PASSWORD` | 그 계정의 비밀번호 |

- 이전에 만든 `UNITY_EMAIL`/`UNITY_PASSWORD`는 새 값으로 **덮어쓴다**(목록에서 이름을 눌러 Update).
- `UNITY_LICENSE`는 삭제한다. 워크플로는 이 값을 쓰지 않지만, 남아 있으면 혼란을 준다.
- 값은 GitHub이 암호화해 저장하고 로그에는 `***`로 가려진다. 저장소 코드와 채팅에는 넣지 않는다.

## 3. 실행

- 푸시(`main`, `feature/**`, `fix/**`)나 PR에서 자동으로 돈다. 손으로 돌리려면 Actions 탭 → CI → Run workflow.
- 결과: 실행 화면 아래 "요약"에 Report가 나오고, `editmode-results` 산출물에 결과 XML이 남는다.

## 4. 실패했을 때

| 증상 | 원인과 조치 |
|---|---|
| "라이선스 시크릿 확인" 실패 | `UNITY_EMAIL`/`UNITY_PASSWORD`가 없다. 2번대로 등록한다. |
| `no space left on device` | 실행기 디스크 부족. "디스크 공간 확보" 단계가 큰 도구를 지운다. 그래도 부족하면 지울 대상을 늘린다. |
| `Invalid Credential`(143.002) | 이메일/비밀번호가 틀렸거나, 소셜 로그인 계정이거나, 2단계 인증이 켜져 있다. 시크릿을 다시 확인한다. |
| 로그가 "second factor / device-verification"을 언급 | Unity가 낯선 IP에서의 로그인을 확인하라는 메일을 보냈을 수 있다. 메일을 승인하고 다시 돌린다. GitHub 실행기는 실행마다 IP가 바뀌어서 반복될 수 있다. |
| 활성화 단계에서 라이선스/자격(entitlement)이 없다는 오류 | 새 계정에 개인 라이선스가 한 번도 발급되지 않았을 수 있다. Unity Hub에 그 계정으로 잠깐 로그인해 "Get a free personal license"를 한 번 진행한 뒤 다시 로그아웃한다. |
| 도커 이미지를 찾을 수 없음 | `ci.yml`의 `UNITY_VERSION`에 해당하는 GameCI 이미지가 없다. 가까운 버전으로 낮춘다. |
| "결과 XML이 없다" | 시험 단계가 시작 전에 실패했다. 위 단계 로그를 본다. |
| 시험 실패로 빨간불 | 시험이 실제로 실패한 것이다. 요약 리포트의 "새 실패"를 확인한다. |

## 5. 알아둘 점

- GameCI와 Unity 쪽 정책 변경으로 이 방법도 깨질 수 있다. 조사 시점은 2026-11-01이다.
- 이 CI는 Testing.Shared 패키지의 자체 시험만 돌린다. Hell's Kitchen을 대상으로 한 전체 CI는 별도 저장소에서 만든다.
