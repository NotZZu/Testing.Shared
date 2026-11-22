using System.Collections.Generic;
using System.Text;

namespace Testing.Shared.Triage
{
    /// <summary>
    /// 분류 모델에 줄 실패 시험 1건의 입력 묶음. NUnit 결과 XML 의 test-case 에서 만든다.
    /// Corpus 가 프롬프트에 그대로 들어가며, 모델이 낸 근거 인용은 여기서만 인정된다.
    /// </summary>
    public sealed class FailureInput
    {
        public string FullName = "";
        public string Name = "";
        public string Assembly = "";
        /// <summary>[Tc("...")] 로 붙인 TC ID. 없으면 빈 문자열.</summary>
        public string Tc = "";
        public List<string> Categories = new List<string>();
        /// <summary>Category 에서 되돌린 요구사항 ID(FR_ORDER_006 → FR-ORDER-006).</summary>
        public List<string> RequirementIds = new List<string>();
        public string Message = "";
        public string StackTrace = "";
        /// <summary>시험 실행 중 남은 출력(Debug.Log 등). 없으면 빈 문자열.</summary>
        public string Output = "";
        public double DurationSeconds;
        /// <summary>길이 제한 때문에 메시지, 스택, 출력 중 일부를 잘랐는지.</summary>
        public bool Truncated;

        /// <summary>프롬프트에 넣는 본문. 항목 머리말은 고정이며 근거 인용 검사도 이 문자열 기준이다.</summary>
        public string Corpus
        {
            get
            {
                var sb = new StringBuilder();
                sb.Append("[시험] ").Append(FullName).Append('\n');
                if (Assembly.Length > 0) sb.Append("[어셈블리] ").Append(Assembly).Append('\n');
                if (Tc.Length > 0) sb.Append("[TC] ").Append(Tc).Append('\n');
                if (Categories.Count > 0) sb.Append("[분류] ").Append(string.Join(", ", Categories)).Append('\n');
                sb.Append("[실패 메시지]\n").Append(Message.Length > 0 ? Message : "(없음)").Append('\n');
                if (StackTrace.Length > 0) sb.Append("[스택]\n").Append(StackTrace).Append('\n');
                if (Output.Length > 0) sb.Append("[출력]\n").Append(Output).Append('\n');
                return sb.ToString();
            }
        }

        /// <summary>검증기에 줄 입력 정보. candidateKeys 는 JQL 중복 조회 결과의 이슈 키다(아직 조회 전이면 비워 둔다).</summary>
        public TriageContext ToContext(ICollection<string> candidateKeys = null)
        {
            return new TriageContext
            {
                TestName = FullName,
                RequirementIds = new List<string>(RequirementIds),
                Corpus = Corpus,
                CandidateKeys = candidateKeys ?? new List<string>(),
            };
        }
    }

    /// <summary>결과 XML 한 개에서 실패 시험을 뽑은 결과.</summary>
    public sealed class FailureExtraction
    {
        public int Total;
        public int Passed;
        public int Skipped;
        /// <summary>분류 대상 실패. 알려진 결함은 뺀다.</summary>
        public List<FailureInput> Failures = new List<FailureInput>();
        /// <summary>알려진 결함 목록에 있어 분류에서 뺀 실패.</summary>
        public List<FailureInput> KnownDefects = new List<FailureInput>();
    }
}
