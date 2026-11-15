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
