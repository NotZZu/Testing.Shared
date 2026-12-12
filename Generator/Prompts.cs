using System;
using System.Collections.Generic;
using System.Text;

namespace Testing.Shared.Generator
{
    /// <summary>생성할 요구사항 1건의 입력.</summary>
    public sealed class RequirementInput
    {
        public string Id;

        /// <summary>요구사항 표의 한 행을 글로 풀어 쓴 것(ID, 기능, 사전조건, 입력, 처리, 기대 결과).</summary>
        public string RowText;

        /// <summary>제공할 명세 본문(§4~§6).</summary>
        public string SpecContext;

        /// <summary>같은 모듈의 다른 요구사항 제목("FR-DROP-002 차징 시작"). 일관성 참고용이며 TC 를 만들지 않는다.</summary>
        public List<string> Siblings = new List<string>();

        /// <summary>시험 진입점 분석(seams.json 의 targets 와 note). 비어 있으면 쓰지 않는다.</summary>
        public string SeamHint;

        /// <summary>seams.json 의 분류(A, B1, B2, B3, C, EXISTING). 없으면 null.</summary>
        public string SeamClass;

        /// <summary>진입점 분석에 적힌 메서드("Class.Method"). 비공개 메서드 호출을 여기로 한정할 때 쓴다.</summary>
        public List<string> SeamMethods = new List<string>();

        /// <summary>
        /// 다른 요구사항에서 실행으로 검증된 case 예시(준비 순서와 단계 모양 참고용). 비어 있으면 쓰지 않는다.
        /// 같은 요구사항의 예시는 넣지 않는다(정답 베끼기 방지).
        /// </summary>
        public string Examples;

        /// <summary>v73: 시험 진입점 메서드의 구현과 그 클래스 필드 선언(--source). 비어 있으면 넣지 않는다.</summary>
        public string SourceExcerpt;

        /// <summary>1단계 근거 문구가 인용할 수 있는 전체 본문.</summary>
        public string Stage1Corpus => RowText + "\n" + SpecContext;
    }

    public static class PromptBuilder
    {
        public sealed class Prompt
        {
            public string System;
            public string User;
        }

        /// <summary>
        /// 모든 시스템 프롬프트 맨 앞에 붙일 참고 지식(예: 테스트 설계 접근법 요약). 비어 있으면 붙이지 않는다.
        /// 호출마다 같은 글자열이 맨 앞에 오므로 로컬 서버의 접두부 캐시가 두 단계에서 함께 재사용된다.
        /// </summary>
        public static string Knowledge { get; set; }

        private static string WithKnowledge(string system)
        {
            return string.IsNullOrWhiteSpace(Knowledge) ? system : Knowledge.TrimEnd() + "\n\n---\n\n" + system;
        }

        private const string Stage1System =
@"당신은 게임 QA 엔지니어다. 요구사항 1건에 대한 테스트 케이스(TC)를 설계한다.

규칙
1. 제공된 요구사항 표와 명세 본문에 적힌 내용만 근거로 삼는다. 적혀 있지 않은 수치나 동작을 지어내지 않는다.
2. TC 하나는 검증 포인트 하나만 다룬다.
3. 숫자 임계값이 있으면 경계 바로 아래와 바로 위를 각각 TC 로 만든다(경계값 분석).
4. 모든 TC 는 evidence.quote 에 기대 결과의 근거가 되는 문구를 제공된 본문에서 글자 그대로 복사한다. 줄이거나 바꿔 쓰지 않는다. 마크다운 강조(**)와 표 구분선은 빼고 복사해도 된다.
5. 다른 요구사항 목록은 맥락을 알려 주는 참고용이다. 그 요구사항의 TC 는 만들지 않는다.
6. 설명이나 코드 펜스 없이 JSON 객체 하나만 출력한다.

출력 형식
{
  ""requirementId"": ""FR-XXX-000"",
  ""testCases"": [
    {
      ""title"": ""한 문장 제목"",
      ""technique"": ""경계값 분석 | 동등 분할 | 상태 전이 | 결정 테이블 | 오류 추측 | 명세 기반 중 하나"",
      ""priority"": ""High | Medium | Low 중 하나"",
      ""precondition"": ""사전조건"",
      ""steps"": [""재현 가능한 절차를 한 줄씩""],
      ""testData"": ""사용하는 입력값"",
      ""expected"": ""관찰 가능하고 판정 가능한 기대 결과"",
      ""evidence"": { ""quote"": ""본문에서 복사한 근거 문구"" }
    }
  ]
}
testCases 는 1~8개다.";

        private const string OpGuide =
@"동작 어휘(이 아홉 가지 외에는 쓸 수 없다)
- create: {""op"":""create"",""as"":""변수"",""type"":""클래스"",""fields"":{""공개필드"":값}}  클래스의 객체를 만든다. fields 는 선택이고 공개 필드·프로퍼티만 쓴다.
  컴포넌트를 이미 만든 객체와 같은 오브젝트에 붙이려면 ""on"":""기존 변수"" 를 더한다. 같은 오브젝트에 있어야 서로를 찾는 컴포넌트에 쓴다.
- awake: {""op"":""awake"",""target"":""변수""}  Unity 가 오브젝트를 시작할 때 부르는 초기화(Awake, OnEnable)를 실행한다. 카탈로그에 '수명주기'가 적힌 클래스에 쓴다.
- setField: {""op"":""setField"",""target"":""변수"",""field"":""필드"",""value"":값}  카탈로그의 '주입 가능 필드'에 있는 비공개 필드에 값을 넣는다.
- call: {""op"":""call"",""target"":""변수"",""method"":""메서드"",""args"":[값],""as"":""결과변수""}  공개 메서드를 부른다. static 이면 target 대신 ""static"":true, ""type"":""클래스""를 쓴다. as 는 선택.
- invokePrivate: call 과 같은 모양이다. 비공개 메서드를 부를 때 쓴다.
- measureDt: {""op"":""measureDt"",""as"":""dt""}  Time.deltaTime 을 읽는다. Time.deltaTime 을 읽는 메서드를 부르기 전에 반드시 먼저 둔다.
- 시간 경과: Time.deltaTime 을 읽는 메서드(Update 등)를 한 번 부르면 한 프레임(약 0.02~0.05초)만 흐른다. 몇 초에 걸쳐 쌓이는 동작(가속, 누르고 있기, 조리, 탐)은 call 이나 invokePrivate 에 ""forSeconds"": 초 를 붙여 그 시간만큼 프레임마다 반복 호출한다. 예: {""op"":""invokePrivate"",""target"":""playerCharacter"",""method"":""Update"",""args"":[],""forSeconds"":1.0}. measureDt 뒤에 두고 as 는 쓰지 않는다. 시간 인자(dt)를 받는 메서드는 forSeconds 대신 그 인자에 초를 넣는다.
- expectLog: {""op"":""expectLog"",""pattern"":""정규식"",""level"":""Error""}  시험 중 나올 것으로 예상되는 로그를 등록한다.
- assume: {""op"":""assume"",""actual"":{""target"":""변수"",""member"":""공개 프로퍼티·필드""},""is"":""비교"",""expected"":값,""why"":""확인하는 이유""}  시험 준비가 제대로 됐는지 확인한다. 검증 대상이 아니므로 evidence 는 없고, 어긋나면 시험은 실패가 아니라 '준비 오류'로 표시된다. 첫 expect 보다 앞에만 두고 case 당 4개까지 쓴다. 비교와 값은 expect 와 같다.
- expect: {""op"":""expect"",""actual"":{""target"":""변수"",""member"":""공개 프로퍼티·필드""},""is"":""비교"",""expected"":값,""tolerance"":수,""evidence"":""근거""}
  비교는 equal, notEqual, approx, greater, less, greaterOrEqual, lessOrEqual, true, false, null, notNull 이다.
  true, false, null, notNull 에는 expected 를 쓰지 않는다. approx 에서만 tolerance 를 쓴다.
  시간에 따라 줄어드는 값은 expected 를 쓰지 않고, 같은 expect 단계에 expectedMinus 키를 둔다. expected 안에 넣지 않는다. 기대값은 '시작값 - dt' 이고 equal, approx 에서만 쓴다.
  모양: {""op"":""expect"",""actual"":{""target"":""변수"",""member"":""멤버""},""is"":""approx"",""expectedMinus"":{""value"":시작값,""dt"":""dt변수""},""tolerance"":수,""evidence"":""근거""}
  evidence 는 요구사항 표 또는 TC 설계의 evidence.quote 에서 글자 그대로 복사한다. 모든 expect 에 필요하다.

값은 숫자, 문자열, 불리언, {""ref"":""변수"",""member"":""공개 멤버""}, {""vec3"":[x,y,z]}, {""enum"":""형식"",""name"":""값""} 중 하나다.
변수 이름은 소문자로 시작하는 영문·숫자이고 C# 예약어는 쓸 수 없다. 변수는 만든 뒤에만 쓸 수 있다.

EditMode 시험 준비 규칙
- Unity 는 EditMode 에서 Awake, Start 같은 시작 함수를 자동으로 부르지 않는다. 시작 함수에서 GetComponent 등으로 채우는 필드는 비어 있다. 카탈로그에 '수명주기'가 있으면 필요한 컴포넌트를 create 의 on 으로 같은 오브젝트에 먼저 붙이고 awake 로 초기화한다. 초기화 대신 setField 로 직접 넣을 수 있는 필드는 카탈로그의 주입 가능 필드를 따른다.
- 데이터 객체는 만들면 모든 값이 기본값(0, None, null, 빈 문자열)이다. 코드가 기본값을 거부할 수 있으므로 시험이 의존하는 값은 모두 직접 정하고, 카탈로그 설명에 적힌 조건이 있으면 따른다.
- 준비에 쓴 호출이 성공했는지 assume 로 확인한다. 불리언을 돌려주는 호출(담기, 놓기, 추가하기 등)은 as 로 결과를 받아 true 인지 assume 한다. 준비가 어긋난 시험이 결함처럼 보이면 안 된다.
- assume 로 검증하려는 결과를 대신 확인하지 않는다. 명세의 기대 결과는 반드시 expect 로 쓴다.
- 같은 오브젝트를 꾸미는 순서는 '본체 만들기 → 필요한 짝 컴포넌트를 on 으로 붙이기 → awake' 이다(가상의 예: {""op"":""create"",""as"":""mover"",""type"":""Mover""}, {""op"":""create"",""as"":""pad"",""type"":""FakePad"",""on"":""mover""}, {""op"":""awake"",""target"":""mover""}). 카탈로그에 'needs' 가 적힌 클래스는 그 형식을 구현한 클래스를 awake 앞에서 on 으로 붙여야 한다. 짝을 setField 로 넣거나 awake 뒤에 붙이면 awake 때 이미 오류가 난다.
- 카탈로그에 '함께 붙는 컴포넌트(RequireComponent)'로 적힌 클래스는 만들 때 자동으로 붙는다. on 으로 또 붙이지 않는다.
- 열거형은 카탈로그의 '열거형 값'에 적힌 이름만 쓴다. 비슷해 보이는 이름을 추측하지 않는다. 맞는 값이 없으면 그 TC 는 변환 불가로 둔다.
- 카탈로그에 '(호출 전에 setField 로 … 를 넣어야 함)' 이 적힌 메서드는 그 필드를 먼저 setField 로 넣고 부른다. 넣지 않으면 메서드가 기본값을 읽어 시험이 우연히 통과하거나 엉뚱하게 실패한다.
- 비공개 필드를 setField 로 만드는 것은 공개 입력이나 호출 순서로 그 상태에 닿을 수 없을 때만 쓴다. 클래스가 스스로 지키는 조건(한 번 정해지면 바뀌지 않는 값, 같은 시점에 함께 바뀌는 값 등)을 깨는 조합은 주입하지 않는다. 그런 상태는 실제로 생길 수 없으므로 시험이 실패해도 결함이 아니다. 만들 수 없는 상태가 필요한 TC 는 변환 불가로 둔다.
- 카탈로그에 '(읽기 전에 필요: …)' 가 적힌 멤버는 안내된 호출이나 주입으로 그 상태를 먼저 만든 뒤 expect 한다. 만든 결과는 assume 로 확인한다. 자동으로 붙는 짝 컴포넌트(RequireComponent)를 호출해야 하면 그 컴포넌트를 create 로 먼저 만들어 변수로 잡고, 본체를 그 변수에 on 으로 붙인다. 상태를 만들 방법이 없으면 그 TC 는 변환 불가로 둔다.";

        private const string FormatExample =
@"형식 예시(가상의 클래스이며 내용을 따라 하지 말고 모양만 참고한다)
{
  ""requirementId"": ""FR-XXX-000"",
  ""cases"": [
    {
      ""name"": ""Lamp_TurnOn_SetsBrightness"",
      ""pattern"": ""P1"",
      ""designIndex"": 0,
      ""steps"": [
        { ""op"": ""create"", ""as"": ""lamp"", ""type"": ""Lamp"" },
        { ""op"": ""call"", ""target"": ""lamp"", ""method"": ""TurnOn"", ""args"": [3] },
        { ""op"": ""expect"", ""actual"": { ""target"": ""lamp"", ""member"": ""Brightness"" }, ""is"": ""equal"", ""expected"": 3, ""evidence"": ""(본문에서 복사한 문구)"" }
      ]
    }
  ]
}";

        private const string PatternGuide =
@"시험 패턴(cases[].pattern 에 쓴다)
- P1 공개 메서드 호출: create, call, expect.
- P2 비공개 필드 주입: setField 로 상태를 만든 뒤 확인.
- P3 비공개 메서드 호출: invokePrivate 로 부른다.
- P4 측정한 deltaTime 으로 기대값 계산: measureDt 를 먼저 두고 Time.deltaTime 을 읽는 메서드를 부른 뒤 expectedMinus 로 확인한다.
- P5 경계값 한 쌍: 임계 바로 아래/위를 각각 다른 case 로 만든다.
- P6 가짜 입력: FakeIntentSource 를 만들어 입력 필드를 setField 로 바꾼다.
- P7 EditMode 의 Destroy 로그: Destroy 를 부르는 경로(Dispose 등)는 호출 전에 expectLog 로 ""Destroy may not be called from edit mode"" 를 등록한다.
- P8 물리 질의 의존: 콜라이더가 필요한 경로. 카탈로그에 사용 방법이 없으면 만들지 않는다.";

        private const string Stage2System =
@"당신은 게임 QA 자동화 엔지니어다. 요구사항 1건의 TC 설계를 실행 계획 JSON 으로 바꾼다. 코드는 쓰지 않는다. 계획은 템플릿이 NUnit 코드로 바꾼다.

규칙
1. 카탈로그에 있는 클래스, 메서드, 필드만 쓴다. 목록에 없는 이름을 지어내지 않는다.
2. TC 설계의 각 TC 를 case 하나로 만들고 designIndex 에 그 TC 의 순서(0부터)를 쓴다. TC 를 코드로 옮길 수 없으면 case 로 만들지 말고 unconvertible 배열에 {""designIndex"": 순서, ""reason"": 사유 한 문장}으로 적는다. 사유에는 카탈로그에 없는 것이나 EditMode 로 만들 수 없는 조건을 구체적으로 쓴다. 모든 TC 가 변환 불가이면 cases 는 빈 배열로 두고 unconvertible 만 채운다. 사유 없이 cases 를 비우지 않는다.
3. 기대값은 요구사항 표와 TC 설계에 적힌 값만 쓴다. 근거 문구는 글자 그대로 복사한다.
4. Time.deltaTime 을 읽는다고 표시된 메서드는 measureDt 후에 부른다.
5. case 이름은 영문으로 시작하는 C# 메서드 이름(영문·숫자·밑줄)이다.
6. 설명이나 코드 펜스 없이 JSON 객체 하나만 출력한다.";

        public static Prompt BuildStage1(RequirementInput req, string previousFeedback) => BuildStage1(req, previousFeedback, null);

        /// <summary>evidence 가 있으면 명세 본문 대신 번호 붙은 근거 목록을 주고, 근거는 번호로만 고르게 한다.</summary>
        public static Prompt BuildStage1(RequirementInput req, string previousFeedback, EvidenceList evidence)
        {
            var sb = new StringBuilder();
            sb.Append("## 요구사항\n").Append(req.RowText).Append("\n\n");

            if (req.Siblings.Count > 0)
            {
                sb.Append("## 같은 모듈의 다른 요구사항(참고용)\n");
                foreach (var s in req.Siblings) sb.Append("- ").Append(s).Append('\n');
                sb.Append('\n');
            }

            if (evidence != null)
                sb.Append("## 근거 목록(요구사항 표와 명세 본문의 각 줄)\n").Append(evidence.PromptText()).Append('\n');
            else
                sb.Append("## 명세 본문\n").Append(req.SpecContext).Append("\n\n");
            sb.Append("## 요청\n").Append(req.Id).Append(" 의 TC 설계를 JSON 으로 출력한다. requirementId 는 ").Append(req.Id).Append(" 이다.\n");
            AppendFeedback(sb, previousFeedback);

            var system = Stage1System.Replace("FR-XXX-000", req.Id);
            if (evidence != null)
                system = system
                    .Replace(Stage1QuoteRule, Stage1RefRule)
                    .Replace("\"evidence\": { \"quote\": \"본문에서 복사한 근거 문구\" }", "\"evidence\": { \"ref\": \"근거 목록의 번호(E1 형식)\" }");
            return new Prompt { System = WithKnowledge(system), User = sb.ToString() };
        }

        private const string Stage1QuoteRule =
            "4. 모든 TC 는 evidence.quote 에 기대 결과의 근거가 되는 문구를 제공된 본문에서 글자 그대로 복사한다. 줄이거나 바꿔 쓰지 않는다. 마크다운 강조(**)와 표 구분선은 빼고 복사해도 된다.";

        private const string Stage1RefRule =
            "4. 모든 TC 는 evidence.ref 에 기대 결과의 근거가 되는 줄의 번호를 근거 목록에서 하나 고른다(예: E3). 기대 결과는 고른 줄에 적힌 내용과 맞아야 한다.";

        public static Prompt BuildStage2(RequirementInput req, string designJson, string catalogText, string previousFeedback) =>
            BuildStage2(req, designJson, catalogText, previousFeedback, false);

        /// <summary>autoEvidence 이면 expect 의 근거를 쓰지 않게 한다. 코드가 TC 설계의 근거를 붙인다.</summary>
        public static Prompt BuildStage2(RequirementInput req, string designJson, string catalogText, string previousFeedback, bool autoEvidence)
        {
            var sb = new StringBuilder();
            sb.Append("## 요구사항\n").Append(req.RowText).Append("\n\n");
            sb.Append("## TC 설계(1단계 결과)\n").Append(designJson).Append("\n\n");
            sb.Append("## 카탈로그(쓸 수 있는 이름의 전부)\n").Append(catalogText).Append('\n');
            sb.Append(Guide(autoEvidence)).Append("\n\n");
            sb.Append(PatternGuide).Append("\n\n");
            sb.Append(Example(autoEvidence, false).Replace("FR-XXX-000", req.Id)).Append("\n\n");
            sb.Append("## 요청\n").Append(req.Id).Append(" 의 실행 계획을 JSON 으로 출력한다. requirementId 는 ").Append(req.Id).Append(" 이다.\n");
            AppendFeedback(sb, previousFeedback);

            return new Prompt { System = WithKnowledge(Stage2Sys(autoEvidence)), User = sb.ToString() };
        }

        /// <summary>TC 하나만 case 로 바꾸게 하는 2단계 프롬프트. 출력은 {"case": {...}} 또는 {"unconvertible": "사유"}.</summary>
        public static Prompt BuildStage2Case(RequirementInput req, string designJson, int designIndex, string designTitle,
            string catalogText, string previousFeedback, bool autoEvidence, bool reasoning = false, bool namingRule = false, bool seamHint = false, string seamShapes = null)
        {
            var sb = new StringBuilder();
            sb.Append("## 요구사항\n").Append(req.RowText).Append("\n\n");
            sb.Append("## TC 설계(1단계 결과)\n").Append(designJson).Append("\n\n");
            sb.Append("## 카탈로그(쓸 수 있는 이름의 전부)\n").Append(catalogText).Append('\n');
            sb.Append(Guide(autoEvidence)).Append("\n\n");
            sb.Append(PatternGuide).Append("\n\n");
            sb.Append(Example(autoEvidence, true)).Append("\n\n");
            if (namingRule) sb.Append(NamingRule).Append("\n\n");
            if (seamHint && !string.IsNullOrWhiteSpace(req.SeamHint))
            {
                sb.Append("## 이 요구사항의 시험 진입점(사전 분석)\n").Append(req.SeamHint.Trim()).Append('\n');
                if (!string.IsNullOrEmpty(seamShapes)) sb.Append("진입점을 부르는 단계의 모양(인자 값은 TC 에 맞춘다):\n").Append(seamShapes);
                sb.Append('\n');
            }
            if (!string.IsNullOrWhiteSpace(req.SourceExcerpt))
            {
                sb.Append("## 진입점 구현 코드(게임 소스 발췌)\n")
                  .Append("진입점이 원하는 경로로 가려면 무엇을 만들고 어떤 필드에 어떤 값을 넣고 어떤 순서로 불러야 하는지 이 코드로 확인한다. 기대값은 코드가 아니라 TC 설계와 명세 근거를 따른다.\n")
                  .Append("```csharp\n").Append(req.SourceExcerpt.Trim()).Append("\n```\n\n");
            }
            if (!string.IsNullOrWhiteSpace(req.Examples))
            {
                sb.Append("## 참고: 같은 클래스를 쓰는 검증된 case(다른 요구사항, Unity 에서 통과했고 행동을 빼면 실패함)\n")
                  .Append("만들기, 붙이기, 초기화, 주입, 호출의 순서와 단계 모양만 참고한다. 확인할 값과 기대값은 이번 TC 설계를 따른다.\n")
                  .Append(req.Examples.Trim()).Append("\n\n");
            }
            sb.Append("## 요청\n").Append("TC 설계의 testCases[").Append(designIndex).Append("] 하나만 변환한다. 제목: ").Append(designTitle).Append('\n')
              .Append("case 의 designIndex 는 ").Append(designIndex).Append(" 이다. 다른 TC 는 만들지 않는다.\n")
              .Append("코드로 옮길 수 있으면 {\"case\": {...}} 를, 옮길 수 없으면 {\"unconvertible\": \"카탈로그에 없는 것이나 EditMode 로 만들 수 없는 조건을 밝힌 사유 한 문장\"} 을 출력한다.\n");
            if (!string.IsNullOrEmpty(previousFeedback))
                sb.Append("이번에는 변환 불가를 고를 수 없다. 아래 문제를 고쳐 case 를 출력한다.\n");
            if (reasoning)
                sb.Append("맨 앞의 reasoning 에 먼저 3~5문장으로 정리한다: 확인할 값과 그 기대값, 만들 객체와 순서(create, on, awake), 준비에 필요한 setField 나 호출, 부를 메서드가 공개인지 비공개인지와 Time.deltaTime 을 읽는지, 기대 결과까지 몇 초가 흘러야 하는지(Time.deltaTime 을 읽는 메서드면 forSeconds 로 그만큼 반복). 그다음 그 정리대로 case 를 쓴다.\n");
            AppendFeedback(sb, previousFeedback);

            var system = Stage2Sys(autoEvidence).Replace(Stage2CasesRule, Stage2SingleRule);
            return new Prompt { System = WithKnowledge(system), User = sb.ToString() };
        }

        private const string NamingRule =
@"변수 이름 규칙(지키지 않으면 출력할 수 없다)
- 객체 변수는 클래스 이름의 첫 글자만 소문자로 바꾼다. IngredientItem 은 ingredientItem, CuttingStation 은 cuttingStation 이다. 같은 클래스를 두 개 만들면 두 번째는 ingredientItem2 다.
- 호출 결과를 받는 변수는 result, result2 이고 measureDt 의 변수는 dt 다.
- 메서드, 주입 필드, 읽을 멤버는 그 변수의 클래스(와 기본 클래스)에 있는 것만 쓸 수 있다.
- 계산이 필요한 숫자 값(기대값 등)은 직접 계산하지 말고 {""expr"": ""0.5 / 1.9""} 처럼 사칙연산 식으로 쓴다. 코드가 계산한다.";

        private const string Stage2CasesRule =
            "2. TC 설계의 각 TC 를 case 하나로 만들고 designIndex 에 그 TC 의 순서(0부터)를 쓴다. TC 를 코드로 옮길 수 없으면 case 로 만들지 말고 unconvertible 배열에 {\"designIndex\": 순서, \"reason\": 사유 한 문장}으로 적는다. 사유에는 카탈로그에 없는 것이나 EditMode 로 만들 수 없는 조건을 구체적으로 쓴다. 모든 TC 가 변환 불가이면 cases 는 빈 배열로 두고 unconvertible 만 채운다. 사유 없이 cases 를 비우지 않는다.";

        private const string Stage2SingleRule =
            "2. 요청에서 지정한 TC 하나만 case 로 만든다. 코드로 옮길 수 없으면 case 대신 unconvertible 에 사유 한 문장을 쓴다. 사유에는 카탈로그에 없는 것이나 EditMode 로 만들 수 없는 조건을 구체적으로 쓴다.";

        private static string Stage2Sys(bool autoEvidence) =>
            autoEvidence ? Stage2System.Replace(" 근거 문구는 글자 그대로 복사한다.", " 근거(evidence)는 쓰지 않는다. 코드가 TC 설계의 근거를 붙인다.") : Stage2System;

        private static string Guide(bool autoEvidence)
        {
            if (!autoEvidence) return OpGuide;
            return OpGuide
                .Replace(",\"evidence\":\"근거\"", "")
                .Replace("  evidence 는 요구사항 표 또는 TC 설계의 evidence.quote 에서 글자 그대로 복사한다. 모든 expect 에 필요하다.", "  expect 에는 evidence 를 쓰지 않는다. 근거는 코드가 TC 설계에서 붙인다.")
                .Replace("검증 대상이 아니므로 evidence 는 없고, ", "");
        }

        private static string Example(bool autoEvidence, bool single)
        {
            var e = autoEvidence ? FormatExample.Replace(", \"evidence\": \"(본문에서 복사한 문구)\"", "") : FormatExample;
            if (!single) return e;
            var start = e.IndexOf("    {\n      \"name\"", StringComparison.Ordinal);
            var end = e.IndexOf("\n    }\n  ]", StringComparison.Ordinal);
            if (start < 0 || end < 0) return e;
            var caseBody = e.Substring(start, end - start + 6).Replace("\n    ", "\n  ");
            return "형식 예시(가상의 클래스이며 내용을 따라 하지 말고 모양만 참고한다)\n{\n  \"case\": " + caseBody.Substring(4) + "\n}";
        }

        // ---------------------------------------------------------------- 묶음 호출(granularity = module | all)

        private const string GroupNote1 =
@"

묶음 출력
요구사항이 여러 건이면 요구사항마다 위 형식의 객체를 하나씩 만들어 {""designs"": [객체, 객체, ...]} 로 감싸 출력한다. 요구사항 하나당 객체 하나이고 requirementId 로 구분한다. 묶음의 다른 요구사항 TC 를 섞지 않는다.";

        private const string GroupNote2 =
@"

묶음 출력
요구사항이 여러 건이면 요구사항마다 위 형식의 객체를 하나씩 만들어 {""plans"": [객체, 객체, ...]} 로 감싸 출력한다. 요구사항 하나당 객체 하나이고 requirementId 로 구분한다.";

        public static Prompt BuildStage1Group(IList<RequirementInput> reqs, string previousFeedback)
        {
            var sb = new StringBuilder();
            sb.Append("## 요구사항 ").Append(reqs.Count).Append("건\n");
            foreach (var r in reqs) sb.Append("### ").Append(r.Id).Append('\n').Append(r.RowText).Append("\n\n");

            sb.Append("## 명세 본문\n").Append(reqs[0].SpecContext).Append("\n\n");
            sb.Append("## 요청\n");
            foreach (var r in reqs) sb.Append("- ").Append(r.Id).Append('\n');
            sb.Append("위 요구사항 각각의 TC 설계를 {\"designs\": [...]} JSON 으로 출력한다.\n");
            AppendFeedback(sb, previousFeedback);

            return new Prompt { System = WithKnowledge(Stage1System + GroupNote1), User = sb.ToString() };
        }

        public static Prompt BuildStage2Group(IList<RequirementInput> reqs, IList<string> designJsons, string catalogText, string previousFeedback)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < reqs.Count; i++)
            {
                sb.Append("## 요구사항 ").Append(reqs[i].Id).Append('\n').Append(reqs[i].RowText).Append("\n\n");
                sb.Append("## TC 설계(1단계 결과) ").Append(reqs[i].Id).Append('\n').Append(designJsons[i]).Append("\n\n");
            }

            sb.Append("## 카탈로그(쓸 수 있는 이름의 전부)\n").Append(catalogText).Append('\n');
            sb.Append(OpGuide).Append("\n\n");
            sb.Append(PatternGuide).Append("\n\n");
            sb.Append(FormatExample).Append("\n\n");
            sb.Append("## 요청\n");
            foreach (var r in reqs) sb.Append("- ").Append(r.Id).Append('\n');
            sb.Append("위 요구사항 각각의 실행 계획을 {\"plans\": [...]} JSON 으로 출력한다.\n");
            AppendFeedback(sb, previousFeedback);

            return new Prompt { System = WithKnowledge(Stage2System + GroupNote2), User = sb.ToString() };
        }

        private static void AppendFeedback(StringBuilder sb, string feedback)
        {
            if (string.IsNullOrEmpty(feedback)) return;
            sb.Append("\n## 직전 응답의 문제\n").Append(feedback)
              .Append("위 문제를 모두 고쳐 JSON 객체 전체를 다시 출력한다.\n");
        }
    }
}
