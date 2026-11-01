# CI 설정 (GitHub Actions + 내 PC 실행기)

Testing.Shared 저장소의 CI(`.github/workflows/ci.yml`)는 푸시할 때마다 **Unity가 이미 설치·활성화된 내 PC**가 자체 시험(EditMode)을 돌리고, GitHub 클라우드가 결과 XML을 Report CLI로 요약해 작업 요약에 붙인다.

## 왜 내 PC에서 돌리는가

GitHub 클라우드 실행기에서 Unity 개인 라이선스를 활성화하는 방법이 이 프로젝트(Unity 6000.3.x)에서는 모두 막혔다. 2026-11-01에 둘 다 시도해 확인했다.

| 방법 | 결과 |
|---|---|
| 계정 방식(`UNITY_EMAIL`/`UNITY_PASSWORD`) | `Invalid Credential`(143.002). Unity 계정이 Google 소셜 로그인이라 비밀번호가 없다. 2단계 인증이나 새 기기 확인이 걸린 계정도 안 된다. |
| `.ulf` 방식(`UNITY_LICENSE`) | `Code 400 ... TimeStamp validation failed`. game-ci/unity-test-runner 이슈 #336과 같은 증상이며 미해결이다. |

내 PC 실행기는 이미 활성화된 Unity를 그대로 쓰므로 이 문제가 없다. GameCI 방식은 `.github/workflows/ci-hosted.yml`에 수동 실행용으로 남겨 두었다. 이슈가 해결되면 다시 기본으로 쓸 수 있다.

## 1. 실행기 설치 (처음 한 번, 사용자가 직접)

필요한 것: Windows PC, Unity 6000.3.8f1(Hub에서 설치, `C:\Program Files\Unity\Hub\Editor\6000.3.8f1`), Unity 개인 라이선스가 활성화된 상태.

1. GitHub 저장소 → Settings → Actions → Runners → **New self-hosted runner** → Windows / x64를 고른다.
2. 화면에 나온 **Download** 명령 묶음을 PowerShell에 차례로 붙여 넣는다(실행기를 `C:\actions-runner` 같은 짧은 경로에 설치하는 것을 권한다).
3. **Configure** 명령 묶음을 실행한다. 이때 화면에 나오는 토큰은 잠깐만 유효하다. 질문이 나오면 이렇게 답한다.
   - runner group: 엔터(기본)
   - runner name: 엔터(기본) 또는 원하는 이름
   - additional labels: 엔터(기본 라벨 `self-hosted`, `Windows`, `X64`로 충분하다)
   - work folder: 엔터(기본)
4. `.\run.cmd`를 실행해 실행기를 켠다. 창에 `Listening for Jobs`가 나오면 준비 끝이다. 서비스로 설치하지 않고 필요할 때만 켜는 것을 권한다.

## 2. 실행

- 실행기가 켜져 있을 때 푸시(`main`, `feature/**`, `fix/**`)나 PR이 오면 자동으로 돈다. 손으로 돌리려면 Actions 탭 → CI → Run workflow.
- 실행기가 꺼져 있으면 작업이 대기 상태로 남는다. 켜면 이어서 실행된다.
- 처음 실행은 임시 프로젝트(`%USERPROFILE%\.testing-shared-ci`)를 만들고 Unity가 가져오기를 하므로 몇 분 걸린다. 이후에는 빠르다.
- 결과: 실행 화면 아래 "요약"에 Report가 나오고, `editmode-results` 산출물에 결과 XML과 Unity 로그가 남는다.

## 3. 실패했을 때

| 증상 | 원인과 조치 |
|---|---|
| 작업이 "Waiting for a runner"에서 멈춤 | 실행기가 꺼져 있다. `run.cmd`를 켠다. |
| `Unity.exe 를 찾을 수 없다` | 6000.3.8f1이 설치되지 않았거나 경로가 다르다. 설치하거나 환경 변수 `UNITY_EXE`에 전체 경로를 지정한다. |
| Unity 종료 코드 2 | 시험이 실패한 것이다. 요약 리포트의 "새 실패"를 본다. |
| 결과 XML이 없다 | Unity가 시험 전에 멈췄다. 산출물의 `editmode.log` 마지막 부분을 본다. |
| 다른 Unity 인스턴스와 충돌 | 임시 프로젝트는 별도라서 Hell's Kitchen을 열어 둬도 되지만, 라이선스나 메모리 문제가 나면 Unity를 모두 닫고 다시 돌린다. |

## 4. 보안과 한계

- 이 저장소는 비공개다. 비공개 저장소의 작업만 내 PC에서 실행하며, 공개 저장소에 self-hosted 실행기를 연결하지 않는다(외부 PR이 내 PC에서 코드를 실행할 수 있다).
- PC가 켜져 있고 실행기가 떠 있어야 CI가 돈다. 항상 도는 CI가 필요하면 GameCI 방식(`ci-hosted.yml`)이 복구되기를 기다리거나 서버를 둬야 한다.
- 로컬에서 같은 시험을 직접 돌리려면 `.\Tools~\run-package-tests.ps1`을 실행한다(Unity 버전은 `-UnityVersion`으로 바꾼다).
