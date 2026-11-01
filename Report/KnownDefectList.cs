using System;
using System.Collections.Generic;

namespace Testing.Shared.Report
{
    /// <summary>실패하지만 원인을 알고 있어 일부러 두는 시험 하나.</summary>
    public sealed class KnownDefect
    {
        /// <summary>TC ID(예: ROUND-008) 또는 시험의 전체 이름.</summary>
        public string Key { get; set; }
        public string Reason { get; set; }
        /// <summary>Jira 키 등. 없으면 빈 문자열.</summary>
        public string Ticket { get; set; }
    }

    /// <summary>
    /// 알려진 결함 목록. 텍스트 파일 한 줄에 하나:
    /// <c>TC또는전체이름 | 사유 | 티켓(선택)</c>. # 로 시작하는 줄과 빈 줄은 무시한다.
    /// </summary>
    public sealed class KnownDefectList
    {
        public List<KnownDefect> Items { get; } = new List<KnownDefect>();

        public static KnownDefectList Parse(string text)
        {
            var list = new KnownDefectList();
            if (string.IsNullOrEmpty(text)) return list;

            var lineNumber = 0;
            foreach (var raw in text.Split('\n'))
            {
                lineNumber++;
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;

                var parts = line.Split('|');
                var key = parts[0].Trim();
                if (key.Length == 0)
                    throw new ReportException("알려진 결함 목록 " + lineNumber + "번째 줄에 TC 가 없다: " + line);

                list.Items.Add(new KnownDefect
                {
                    Key = key,
                    Reason = parts.Length > 1 ? parts[1].Trim() : "",
                    Ticket = parts.Length > 2 ? parts[2].Trim() : ""
                });
            }
            return list;
        }

        /// <summary>시험이 목록의 항목과 맞으면 그 항목을, 아니면 null 을 돌려준다. TC 는 대소문자를 구분하지 않는다.</summary>
        public KnownDefect Find(CaseResult result)
        {
            foreach (var item in Items)
            {
                if (result.Tc.Length > 0 && string.Equals(item.Key, result.Tc, StringComparison.OrdinalIgnoreCase))
                    return item;
                if (string.Equals(item.Key, result.FullName, StringComparison.Ordinal))
                    return item;
            }
            return null;
        }
    }
}
