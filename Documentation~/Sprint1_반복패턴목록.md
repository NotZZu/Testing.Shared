# Sprint 1 산출물: 반복 패턴 목록

작성일 2026-10-23 / 과제 Testing.Shared (Unity Test Framework 기반 재사용형 테스트 하네스)

## 이 문서가 하는 일

계획서는 "반복이 확인된 코드만 공통 모듈로 뺀다"고 정했습니다. 이 문서는 Hell's Kitchen Core 테스트 8개 파일(`Assets/_Project/Tests/EditMode/`)을 훑어 어떤 코드가 몇 번, 어느 파일에서 반복되는지 적고, 모듈로 뺄지 말지 판정합니다. Sprint 2는 이 표의 "추출" 판정만 구현합니다.

## 집계 방법

테스트 파일 전체를 `grep -c`로 세었습니다. 같은 줄에 두 번 나오면 두 번으로 셌고, 선언과 사용을 구분해야 하는 항목은 사용 지점만 셌습니다. 기준 파일은 Sprint 1 시점에 제출한 8개 파일(약 68KB)이며, 이후 수정하지 않은 상태입니다.

## 판정 기준

- 서로 다른 파일 2곳 이상, 또는 한 파일에서 3회 이상 반복되면 추출 후보입니다.
- 게임 도메인(재료·레시피·주문)에 묶인 코드는 후보여도 Testing.Shared에 넣지 않습니다. 계획서가 공유 모듈의 게임 코드 참조를 금지하기 때문입니다. 이런 코드는 Hell's Kitchen 테스트 어셈블리 안에서 새 모듈의 범용 기반 클래스를 써서 정리합니다.
- NUnit이 이미 한 줄로 해결해 주는 것은 추출하지 않습니다.

## 반복 패턴 표

| 번호 | 패턴 | 횟수와 위치 | 판정 | 대상 모듈 |
|---|---|---|---|---|
| P1 | TC 추적 태그 `[Category("FR-…"), Property("TC","…")]` | 98쌍. DifficultySettings 9, IngredientMultiset 9, OrderBoard 34, RecipeResolver 11, RoundSimulation 22, Score 13 | 추출 | Traceability |
| P2 | 부동소수 비교 `Is.EqualTo(x).Within(tol)` | 22회. 허용오차는 0.0001f가 16, 0.00001f가 3, 0.01f가 3. DifficultySettings 12, OrderBoard 6, RoundSimulation 2, Score 2 | 추출 | Asserts |
| P3 | 값 순서를 정해 둔 난수 공급자 `FakeRandom` | 값을 지정하는 호출 6회(모두 OrderBoard), 그 밖에 보드 생성 헬퍼의 기본값 1회, 예외 시험 2회, RoundSimulation 헬퍼 1회. 클래스 안에서는 int용과 float용 큐 로직이 똑같이 두 벌 | 추출(순서 큐 부분만) | Fakes |
| P4 | 시간을 1초씩 흘리는 반복문 `for (…) board.Tick(1f, snap, true)` | 3회(49·499·199번). 모두 OrderBoard | 추출 | Fakes (가상 시계) |
| P5 | 시험용 객체를 필드 나열로 만드는 코드: 레시피 3종(`Menu`), 난이도 2종(`Difficulty.Spec`, `Flat`) | 레시피 정의 3곳, 난이도 설정 초기화 2곳, 이들을 만드는 `Difficulty.Snapshot(…)` 호출 33회. 정의는 모두 `TestSupport.cs` 한 파일에 있음 | 부분 추출 | Builders (범용 기반 클래스만) |
| P6 | 재료 상수 8개(`Ingredients.Bun` 등) | 정의는 1곳, 사용은 RecipeResolver 24회, IngredientMultiset 22회, OrderBoard 10회, RoundSimulation 2회 | 추출 안 함 | HK 테스트 어셈블리에 유지 |
| P7 | 단발 `Tick(초)` 호출 | OrderBoard 25회, RoundSimulation 21회 | 추출 안 함 | 시나리오마다 인수가 곧 시험 값이라 감쌀 이유가 없음 |
| P8 | `Assert.Throws<ArgumentException>` | 4회 | 추출 안 함 | NUnit 한 줄로 충분 |
| P9 | `[TestCase]` 표 | 50개(Score 42, DifficultySettings 8) | 추출 안 함 | NUnit 기능으로 충분 |
| P10 | `[SetUp]` | 4회 | 추출 안 함 | 파일마다 만드는 대상이 다름 |

## 판정 이유를 조금 더

P1은 가장 확실합니다. 98개 TC가 모두 같은 두 줄을 손으로 적고 있어서, 오타가 나도 컴파일러가 못 잡고 나중에 리포트 단계에서야 드러납니다. 속성 두 개로 묶으면 오타를 실행 전에 걸러내는 검사와 요구사항별 커버리지 집계(Sprint 3의 Report 모듈)가 같은 근거를 씁니다.

P2는 허용오차가 세 가지로 갈려 있습니다. 같은 의미의 비교를 쓰는 사람마다 다른 숫자로 적는 구조라서, 이름 붙은 상수 세 개(Tight, Default, Loose)로 정리하면 값의 의도가 읽힙니다.

P3에서 공유할 수 있는 부분은 "넣어 둔 값을 차례로 내주고, 바닥나면 마지막 값을 되풀이한다"는 동작뿐입니다. `IRandomSource`는 게임 Core의 인터페이스라서 구현 클래스는 HK 테스트 쪽에 남깁니다. 같은 큐 로직을 int와 float에 두 번 쓰던 것은 제네릭 하나로 합칩니다.

P4는 반복 횟수가 49·499·199로 적혀 있는데, 이는 시작할 때 주문 1건이 먼저 생기고 1초씩 흘려 합계 50건·500건·200건을 만든다는 뜻입니다. 이 계산은 코드만 봐서는 읽히지 않습니다. 총 시간과 한 번에 흘릴 시간을 받는 가상 시계로 바꾸면 `RunFor(49f, 1f, …)`처럼 흘린 시간이 그대로 드러납니다.

P5는 필드를 하나씩 대입하는 코드가 반복되지만, 대상 타입이 HK의 `RecipeData`와 `DifficultySettings`입니다. 그래서 공유 모듈에는 "기본값에서 시작해 `With`로 일부만 바꾸고 `Build`로 만든다"는 범용 틀(`Builder<TSelf,T>`)만 넣고, 레시피·난이도 빌더는 HK 테스트 어셈블리에 둡니다.

## 보류한 관찰 한 가지

`DIFF-009`는 단조성을 확인하려고 `+ 0.00001f`를 손으로 더한 비교를 3줄 씁니다. 한 테스트 안에서만 나오므로 지금은 반복으로 치지 않고, 다른 곳에서 같은 모양이 나오면 Asserts에 "단조 비교"를 더합니다.

## Sprint 2에서 실제로 만드는 것

| 모듈 | 내용 | 대응 패턴 |
|---|---|---|
| Testing.Shared.Traceability | `Requirement`, `Tc` 속성, 요구사항별 테스트 모음 | P1 |
| Testing.Shared.Asserts | `Check.Approx`, `Check.InRange`, `Tolerance` 상수 3개 | P2 |
| Testing.Shared.Fakes | `ScriptedSequence<T>`, `VirtualClock` | P3, P4 |
| Testing.Shared.Builders | 범용 `Builder<TSelf,T>` (`With`, `Build`, `BuildMany`) | P5 |

네 모듈은 서로 참조하지 않고 게임 코드도 참조하지 않습니다. 이 조건은 모듈 독립성 가드 테스트로 확인합니다.

## 후속 조사: 재료·주문 빌더 (2026-10-24)

계획서의 Sprint 2에는 "재료·주문 빌더"가 있습니다. 실제로 필요한지 확인하려고 8개 테스트 파일에서 재료와 주문을 만드는 코드를 다시 세었습니다.

| 대상 | 조사 결과 | 판정 |
|---|---|---|
| 재료 (`IngredientStack`) | 테스트 본문에서 `new IngredientStack(...)`으로 직접 만든 곳이 0회. `TestSupport.cs`의 상수 8개(`Ingredients.Bun` 등)를 가져다 씀 | 보류. 이미 한 곳에 모여 있어 빌더가 더할 것이 없음 |
| 주문 (`Order`) | 테스트에서 `new Order(...)`으로 만든 곳이 0회. 주문은 `OrderBoard`가 만들고, 테스트는 `OrderAdded` 이벤트나 `ActiveOrders`로 받아서 확인함 | 보류. 직접 만들 일이 없음 |
| 접시 (`IngredientMultiset`) | `PlateOf.Of(...)` 17회, `PlateOf.Burger()` 12회로 합계 29회. 헬퍼가 `TestSupport.cs`에 이미 있음 | 현재 헬퍼 유지. 게임 타입에 묶여 있어 공유 모듈로는 뺄 수 없음 |
| 이벤트 수집 `x += list.Add` | 8회(OrderBoard 4, RoundSimulation 4). 코드는 두 줄 | 추출 안 함. 한 줄짜리 구독이라 감싸면 읽기만 어려워짐 |

계획서의 원칙은 "반복이 확인된 코드만 공통화한다"입니다. 재료와 주문 빌더는 반복이 없어서 만들지 않기로 하고, 이를 계획서 대비 변경으로 기록합니다. 레시피와 난이도 빌더는 반복이 있었으므로(Sprint 2에서 `Builder<TSelf,T>` 위에 구현) 계획서의 "빌더" 항목은 이 두 가지로 충족한 것으로 봅니다. 나중에 주문을 직접 만들어야 하는 테스트가 생기면 그때 `Builder<OrderBuilder, Order>`를 HK 테스트 쪽에 추가하면 됩니다.
