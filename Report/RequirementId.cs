using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Testing.Shared.Report
{
    /// <summary>
    /// 요구사항 ID(FR-ORDER-006 형태) 판별과 변환.
    /// NUnit Category 에는 - 를 못 쓰므로 결과 XML 에는 FR_ORDER_006 으로 들어 있다. 여기서 원래 형태로 되돌린다.
    /// ID 자체에 _ 가 들어 있는 체계에서는 쓸 수 없다.
    /// </summary>
    public static class RequirementId
    {
        private static readonly Regex Exact = new Regex(@"^[A-Z]{2,4}-[A-Z0-9]+-\d{2,4}$", RegexOptions.CultureInvariant);
        private static readonly Regex Finder = new Regex(@"\b[A-Z]{2,4}-[A-Z0-9]+-\d{2,4}\b", RegexOptions.CultureInvariant);

        /// <summary>Category 이름이 요구사항 ID 이면 원래 ID 를, 아니면 null 을 돌려준다.</summary>
        public static string FromCategory(string category)
        {
            if (string.IsNullOrEmpty(category)) return null;
            var id = category.Replace('_', '-');
            return Exact.IsMatch(id) ? id : null;
        }

        /// <summary>
        /// 문서(예: 기능 명세서) 본문에서 요구사항 ID 를 모두 찾는다. 등장 순서, 중복 제거.
        /// pattern 을 주지 않으면 기본 형태(AB-XYZ-123)를 찾는다. 문서 번호처럼 ID 가 아닌 것이 섞이면 pattern 으로 좁힌다.
        /// </summary>
        public static List<string> FindAll(string text, string pattern = null)
        {
            var found = new List<string>();
            if (string.IsNullOrEmpty(text)) return found;
            var finder = pattern == null ? Finder : new Regex(pattern, RegexOptions.CultureInvariant);
            foreach (Match m in finder.Matches(text))
                if (!found.Contains(m.Value)) found.Add(m.Value);
            return found;
        }

        /// <summary>ID 의 영역(앞 두 토막). FR-ORDER-006 → FR-ORDER. 토막이 둘 미만이면 ID 전체.</summary>
        public static string AreaOf(string id)
        {
            var parts = id.Split('-');
            return parts.Length >= 3 ? parts[0] + "-" + parts[1] : id;
        }
    }
}
