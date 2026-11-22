using System;
using System.Collections.Generic;

namespace Testing.Shared.Triage
{
    /// <summary>검토용 이슈 초안. action 이 create 일 때만 존재한다.</summary>
    public sealed class IssueDraft
    {
        public string IssueType;
        public string Priority;
        public List<string> Labels = new List<string>();
        public string Description;
    }

    /// <summary>실패 시험 1건에 대한 분류 결과.</summary>
    public sealed class TriageResult
    {
        public string TestName;
        public List<string> RequirementIds = new List<string>();
        public string Category;
        public string Confidence;
        public string Summary;
        public List<string> Evidence = new List<string>();
        public string SuspectedCause;
        public List<string> DuplicateOf = new List<string>();
        public string Action;
        public IssueDraft IssueDraft;

        /// <summary>사람이 먼저 봐야 하는 건인지. 확신이 낮거나 판단 불가이거나 새 이슈를 제안하면 true.</summary>
        public bool NeedsHumanReview =>
            Confidence == TriageValidator.Low ||
            Category == TriageValidator.Unknown ||
            Action == TriageValidator.Create;
    }

    /// <summary>검증에 필요한 입력 쪽 정보. 모델 출력이 여기에 없는 것을 인용하거나 지어내면 거부한다.</summary>
    public sealed class TriageContext
    {
        /// <summary>이번 입력 묶음의 시험 이름. 비어 있으면 이름 일치 검사를 하지 않는다.</summary>
        public string TestName;

        /// <summary>입력에 연결된 요구사항 ID. 모델이 낸 requirementIds 는 이 안에서만 고를 수 있다.</summary>
        public ICollection<string> RequirementIds = new List<string>();

        /// <summary>입력 묶음 본문(실패 메시지, 스택, 시험 코드). 근거 인용은 여기서만 가능하다.</summary>
        public string Corpus = "";

        /// <summary>JQL 중복 조회로 얻은 이슈 키. duplicateOf 는 이 안에서만 고를 수 있다.</summary>
        public ICollection<string> CandidateKeys = new List<string>();
    }
}
