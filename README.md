# Testing.Shared

Unity Test Framework 위에서 쓰는 재사용 테스트 하네스입니다. 게임 코드를 모르는 범용 도구만 담았고, 모듈마다 독립된 asmdef라서 필요한 것만 붙이고 뗄 수 있습니다.

현재 버전은 0.1.0(Sprint 2)이며 Builders, Asserts, Fakes, Traceability 네 모듈이 들어 있습니다. Report, Generator, Triage는 Sprint 3~5에서 추가합니다.

## 모듈

| 모듈 | 어셈블리 | 내용 |
|---|---|---|
| Builders | `Testing.Shared.Builders` | `Builder<TSelf,T>`: 기본값에서 시작해 `With`로 일부만 바꾸고 `Build`로 만드는 틀. `BuildMany`로 여러 개를 한 번에 만든다 |
| Asserts | `Testing.Shared.Asserts` | `Check.Approx`(부동소수 비교), `Check.InRange`, 허용오차 상수 `Tolerance.Tight/Default/Loose` |
| Fakes | `Testing.Shared.Fakes` | `ScriptedSequence<T>`(정한 값을 순서대로 돌려주는 Fake 속 재료), `VirtualClock`(`Advance`, `RunFor`로 시간을 주입) |
| Traceability | `Testing.Shared.Traceability` | `[Requirement("FR-…")]`, `[Tc("…")]` 속성과 요구사항↔테스트 연결표(`RequirementMap.Scan`). Unity의 NUnit은 Category 이름에 `, ! + -`를 허용하지 않아서, Category에는 `-`를 `_`로 바꾼 이름(`FR_ORDER_006`)이 들어가고 원래 ID는 `Id`에 남는다 |

네 모듈은 서로 참조하지 않고 게임 코드도 참조하지 않습니다. `Tests/ModuleIndependenceTests.cs`가 asmdef와 소스를 읽어 이 조건을 계속 확인합니다.

## 쓰는 법

프로젝트의 테스트 asmdef에서 필요한 모듈만 `references`에 적습니다. Hell's Kitchen은 네 모듈을 모두 씁니다.

```
"references": [
    "HellsKitchen.Core",
    "Testing.Shared.Builders",
    "Testing.Shared.Asserts",
    "Testing.Shared.Fakes",
    "Testing.Shared.Traceability"
]
```

게임 타입에 묶인 코드는 이 패키지에 넣지 않고 프로젝트 쪽에서 만듭니다. 예를 들어 레시피 빌더는 Hell's Kitchen 테스트 어셈블리에서 `Builder<RecipeBuilder, RecipeData>`를 상속해 만들고, 난수 Fake는 `IRandomSource`를 구현하되 값 공급만 `ScriptedSequence`에 맡깁니다.

```csharp
[Test, Requirement("FR-ORDER-006"), Tc("ORDER-012")]
public void 예시()
{
    var random = new FakeRandom().WithInts(0, 1).WithFloats(0.25f);
    new VirtualClock().RunFor(49f, 1f, dt => board.Tick(dt, snap, true));
    Check.Approx(order.RemainingSeconds, 165f, Tolerance.Default);
}
```

## Unity 프로젝트에 연결하기

이 저장소 전체가 Unity 패키지입니다(`package.json`). 프로젝트의 `Packages/manifest.json`에 두 가지를 추가합니다.

```
"dependencies": {
    "com.shlee.testing-shared": "https://github.com/NotZZu/Testing.Shared.git#v0.1.0"
},
"testables": [ "com.shlee.testing-shared" ]
```

`#v0.1.0`은 태그(버전)입니다. 버전을 올릴 때는 이 값만 바꿉니다. 저장소가 비공개이므로 Unity를 실행하는 PC(또는 CI)에서 해당 저장소를 읽을 수 있는 GitHub 인증이 필요합니다. `testables`를 넣어야 이 패키지의 자체 테스트가 Test Runner에 보입니다.

로컬에서 패키지를 직접 고치며 쓸 때는 git URL 대신 `"file:../../Test.Shared"`처럼 폴더 경로를 쓸 수 있습니다. `file:` 경로는 프로젝트의 `Packages` 폴더 기준이고, 이 방식은 해당 PC에서만 동작하므로 CI에는 쓰지 않습니다.

## 자체 테스트

`Tests/`에 모듈별 테스트와 독립성 가드가 있습니다. Unity의 Test Runner(EditMode)에서 `Testing.Shared.Tests`를 실행합니다. 견본 클래스는 추상 클래스로 두어서 실제 테스트로 실행되지 않습니다.

## 폴더

```
Test.Shared/
  package.json
  README.md
  Builders/  Asserts/  Fakes/  Traceability/    각 모듈 (asmdef 포함)
  Tests/                                         자체 테스트 (Testing.Shared.Tests)
  Documentation~/                                문서 (Unity가 가져가지 않는 폴더)
```

## 설계 규칙

- 반복이 확인된 코드만 모듈로 뺍니다. 근거는 `Documentation~/Sprint1_반복패턴목록.md`에 있습니다.
- 모듈 asmdef는 `UNITY_INCLUDE_TESTS` 조건이 붙어 있어 플레이어 빌드에는 들어가지 않습니다.
- NUnit이 이미 해결해 주는 것(`TestCase`, `Assert.Throws`, `SetUp`)은 감싸지 않습니다.
