using System.Collections.Generic;
using System.Linq;

namespace Testing.Shared.Generator
{
    /// <summary>
    /// 약한 시험 탐지용 쌍둥이 case. 첫 확인(expect, expectLog) 바로 앞의 행동 단계(call, invokePrivate)를 뺀 case 를 만든다.
    /// 원래 시험과 쌍둥이가 둘 다 통과하면, 그 단언은 행동 없이도 성립하므로 행동의 결과를 확인하지 못한 시험으로 본다.
    /// "아무 일도 일어나지 않음"을 확인하는 시험은 쌍둥이도 통과하는 게 정상이라, 판정은 의심으로만 쓴다.
    /// </summary>
    public static class PlanTwin
    {
        public const string Suffix = "_NoAct";

        /// <summary>뺄 행동 단계가 없거나, 행동 결과를 변수로 받아 뒤에서 쓰면 null.</summary>
        public static PlanCase WithoutAction(PlanCase pc)
        {
            var first = pc.Steps.FindIndex(s => s.Op == "expect" || s.Op == "expectLog");
            if (first < 0) return null;
            var remove = new List<int>();
            for (var i = first - 1; i >= 0; i--)
            {
                var op = pc.Steps[i].Op;
                if (op == "measureDt") continue;       // assume 앞은 준비 단계라 거기서 멈춘다
                if (op != "call" && op != "invokePrivate") break;
                remove.Add(i);
            }
            if (remove.Count == 0) return null;
            var names = remove.Select(i => pc.Steps[i].As).Where(a => !string.IsNullOrEmpty(a)).ToList();
            if (names.Count > 0 && pc.Steps.Where((s, i) => !remove.Contains(i)).Any(s => Uses(s, names))) return null;

            var twin = new PlanCase { Name = pc.Name + Suffix, Pattern = pc.Pattern, DesignIndex = pc.DesignIndex };
            for (var i = 0; i < pc.Steps.Count; i++)
                if (!remove.Contains(i)) twin.Steps.Add(pc.Steps[i]);
            return twin;
        }

        public static ExecPlan WithoutAction(ExecPlan plan)
        {
            var t = new ExecPlan { RequirementId = plan.RequirementId };
            foreach (var c in plan.Cases)
            {
                var w = WithoutAction(c);
                if (w != null) t.Cases.Add(w);
            }
            return t;
        }

        private static bool Uses(PlanStep s, List<string> names)
        {
            if (names.Contains(s.Target) || names.Contains(s.On) || names.Contains(s.ActualTarget)) return true;
            var values = new List<PlanValue>(s.Args);
            values.AddRange(s.Fields.Select(f => f.Value));
            values.Add(s.Value); values.Add(s.Expected); values.Add(s.ExpectedMinusValue);
            return values.Any(v => v != null && v.RefName != null && names.Contains(v.RefName));
        }
    }
}
