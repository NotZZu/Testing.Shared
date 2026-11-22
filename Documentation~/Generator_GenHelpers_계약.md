# GenHelpers 계약

생성된 시험 코드는 `GenHelpers` 의 고정 함수만 부른다. `GenHelpers` 는 시험 프로젝트가 제공하는 사람이 검토한 코드다.
Generator 는 이 파일을 만들지 않으므로, 새 프로젝트에 붙일 때는 아래 함수를 모두 갖춘 `GenHelpers` 를 만든다.

| 함수 | 쓰이는 단계 | 하는 일 |
|---|---|---|
| `Component<T>(name)` | create | 새 오브젝트를 만들어 컴포넌트를 붙인다 |
| `AddTo<T>(owner)` | create 의 `on` | 이미 만든 컴포넌트와 같은 오브젝트에 새 컴포넌트를 붙인다 |
| `Scriptable<T>()` | create (데이터 객체) | ScriptableObject 를 만든다 |
| `Awake(target)` | awake | Unity 가 시작할 때 부르는 `Awake`, `OnEnable` 을 이 순서로 직접 실행한다. 없는 함수는 건너뛴다 |
| `SetMember`, `SetField` | create 의 fields, setField | 공개 멤버, 비공개 필드(백킹 필드 포함)에 값을 넣는다 |
| `Invoke`, `InvokeStatic` | invokePrivate | 비공개 메서드를 부른다 |
| `MeasureDt` | measureDt | `Time.deltaTime` 을 읽고 0 이하이면 Inconclusive 처리한다 |
| `Cleanup` | TearDown | 만든 오브젝트를 모두 지운다 |

## 시험 준비 단계 (EditMode)

- EditMode 에서는 `Awake`, `Start` 가 자동으로 불리지 않는다. `GetComponent` 로 채우는 필드가 비어 있게 된다.
  카탈로그에 `lifecycle` 을 적은 클래스는 `create` 의 `on` 으로 필요한 컴포넌트를 같은 오브젝트에 붙인 뒤 `awake` 로 초기화한다.
- `assume` 단계는 준비가 맞는지 확인한다. 어긋나면 시험이 실패가 아니라 Inconclusive 로 표시되어, 준비 오류가 게임 결함처럼 보이지 않는다.
  첫 `expect` 앞에만 두고 case 당 4개까지 쓸 수 있다.

## 카탈로그 항목

| 항목 | 뜻 |
|---|---|
| `requires` | 만들면 자동으로 같이 붙는 컴포넌트(RequireComponent) |
| `lifecycle` | 클래스가 정의한 수명주기 메서드. 생략하면 알 수 없는 것으로 보고 `awake` 를 막지 않는다. `[]` 이면 없다는 뜻이라 `awake` 를 거부한다 |
| `needs` | `awake` 전에 같은 오브젝트에 있어야 하는 형식(클래스나 인터페이스 이름). 채우지 않고 `awake` 하는 계획은 검증에서 거부한다 |
| `implements` | 클래스가 구현하는 인터페이스. `needs` 를 채울 수 있는 클래스를 찾는 데 쓴다 |
| `needsSet` (메서드) | 메서드가 읽는 주입 필드 목록. 호출 전에 `setField` 로 넣지 않은 계획을 거부한다. 기본값을 읽어 시험이 우연히 통과하는 일을 막는다 |
| `needsState` (멤버) | 멤버를 읽기 전에 만들어 둬야 하는 상태. `describe` 는 상태 설명, `via` 는 상태를 만드는 방법 목록(`type`, 그리고 `method` 호출 또는 `field` 주입). 같은 오브젝트에서 그 방법을 쓰지 않고 읽는 계획을 거부한다 |
| `companions` (클래스) | 그 클래스를 시험할 때 함께 만들어야 하는 보조 클래스. 요구사항의 대상 클래스를 고를 때 프롬프트에 함께 넣는다. 없으면 CLI 안의 예전 표를 쓴다 |
| `enums[].values` | 열거형 값 이름 목록. 적으면 목록에 없는 값 이름을 쓴 계획을 거부한다. 생략하면 막지 않는다 |

## 검증기가 미리 막는 오류

| 오류 | 검증 메시지가 알려 주는 것 |
|---|---|
| 열거형에 없는 값 이름 | 가능한 값 목록 |
| `needsSet` 필드를 넣지 않고 메서드를 호출하거나 `invokePrivate` 함 | 넣어야 하는 필드 이름과 `setField` 사용 안내 |
| `needs` 를 채우지 않은 `awake` (setField 로 넣었거나 awake 뒤에 붙인 경우 포함) | 붙일 수 있는 클래스 목록과 `create` 의 `on` 사용법 |
| `needsState` 상태를 만들지 않고 멤버를 읽음 (다른 오브젝트에서 만든 상태는 인정하지 않음) | 필요한 상태 설명과 같은 오브젝트에서 부를 `Type.Method` 호출 |
| `expected` 안에 `expectedMinus` 를 넣음 | `expectedMinus` 는 `expected` 와 같은 층의 키이며 이때 `expected` 는 쓰지 않는다는 설명과 올바른 모양 |
| 같은 오브젝트에 이미 붙은 형식을 `on` 으로 또 붙임 (`requires` 로 자동 부착된 것 포함) | 먼저 만들고 본체를 그 변수에 `on` 으로 붙이는 방법 |
