# CI 설정 (GitHub Actions)

Testing.Shared 저장소의 CI(`.github/workflows/ci.yml`)는 푸시할 때마다 헤드리스 Unity로 자체 시험(EditMode)을 돌리고, Report CLI로 작업 요약을 만든다.
이 문서는 처음 한 번 해야 하는 설정과, 실패했을 때 확인할 곳을 적는다.

## 1. 시크릿 등록 (사용자가 직접)

저장소 → Settings → Secrets and variables → Actions → New repository secret.

| 이름 | 값 | 필수 |
|---|---|---|
| `UNITY_EMAIL` | Unity 계정 이메일 | 필수 |
| `UNITY_PASSWORD` | 그 계정의 비밀번호 | 필수 |
| `UNITY_LICENSE` | Unity Hub에서 개인 라이선스를 받은 뒤 `C:\ProgramData\Unity\Unity_lic.ulf` 파일의 내용 전체 | 계정 방식이 실패할 때만 |

- 값은 GitHub이 암호화해 저장하고, 로그에는 `***`로 가려진다. 저장소 코드나 커밋에는 넣지 않는다.
- 비밀번호가 다른 서비스와 같다면 CI 전용 Unity 계정을 따로 만드는 편이 안전하다.

## 2. 실행

- 푸시(`main`, `feature/**`, `fix/**`)나 PR에서 자동으로 돈다.
- 손으로 돌리려면 Actions 탭 → CI → Run workflow.
- 결과: 해당 실행 화면 아래쪽 "요약"에 Report 마크다운이 나오고, `editmode-results` 산출물에 결과 XML이 남는다.

## 3. 실패했을 때

| 증상 | 원인과 조치 |
|---|---|
| "라이선스 시크릿 확인" 단계 실패 | `UNITY_EMAIL`/`UNITY_PASSWORD`가 없다. 1번대로 등록한다. |
| "EditMode 시험" 단계에서 `Code 400: TimeStamp validation failed` 등 활성화 오류 | game-ci/unity-test-runner 이슈 #336과 같은 증상이다. `UNITY_LICENSE`(.ulf)도 등록해 다시 돌려 본다. 그래도 안 되면 자체 호스팅 실행기(내 PC)로 전환한다. |
| `no space left on device` (도커 이미지 내려받기 중) | 실행기 디스크 부족이다. `ci.yml`의 "디스크 공간 확보" 단계가 큰 도구를 지운다. 그래도 부족하면 지울 대상을 늘린다. |
| 도커 이미지를 찾을 수 없음 | `ci.yml`의 `UNITY_VERSION`에 해당하는 GameCI 이미지가 없다. 가까운 버전으로 낮춘다. |
| "결과 XML이 없다" | 시험 단계가 시작 전에 실패한 것이다. 위 단계 로그를 본다. |
| 시험 실패로 빨간불 | 시험이 실제로 실패한 것이다. 요약 리포트의 "새 실패"를 확인한다. |

## 4. 알아둘 점

- Unity 개인 라이선스를 CI에서 쓰는 방법은 GameCI와 Unity 쪽 정책 변화로 자주 깨진다(관련 이슈: game-ci/unity-test-runner #336, game-ci/documentation #408). 조사 시점은 2026-11-01이다.
- 이 CI는 Testing.Shared 패키지의 자체 시험만 돌린다. Hell's Kitchen을 대상으로 한 전체 CI는 별도 저장소에서 만든다.
