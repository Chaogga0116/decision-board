namespace DecisionBoard.Api.Domain;

public record WorkflowStage(string Key, int? Id, ItemKind Kind, string Name, int Order,
    bool IsInitial, bool IsTerminal, int? AgentId, bool RequiresApproval);

public record WorkflowTransition(string FromKey, string ToKey);

public static class WorkflowValidator
{
    public static List<string> Validate(IReadOnlyList<WorkflowStage> stages,
        IReadOnlyList<WorkflowTransition> transitions, IReadOnlyList<Stage> existing, IReadOnlySet<int> agentIds)
    {
        var reasons = new List<string>();
        if (stages.Any(s => string.IsNullOrWhiteSpace(s.Key)) ||
            stages.Select(s => s.Key).Distinct().Count() != stages.Count)
            reasons.Add("階段代號不得空白或重複");
        var ids = stages.Where(s => s.Id.HasValue).Select(s => s.Id!.Value).ToArray();
        if (ids.Distinct().Count() != ids.Length) reasons.Add("同一階段編號不可重複使用");
        foreach (var stage in stages)
        {
            if (!Enum.IsDefined(stage.Kind)) reasons.Add("卡片種類必須是 Story 或 Task");
            if (stage.Id.HasValue && !existing.Any(s => s.Id == stage.Id && s.Kind == stage.Kind))
                reasons.Add($"「{stage.Name}」的編號不屬於本專案或變更了卡片種類");
            if (string.IsNullOrWhiteSpace(stage.Name) || stage.Name.Length > 30)
                reasons.Add("階段名稱必須為 1～30 字");
            if (stage.IsInitial && stage.IsTerminal) reasons.Add($"「{stage.Name}」的起點與終點必須不同");
            if (stage.IsTerminal && stage.AgentId.HasValue) reasons.Add($"終點「{stage.Name}」不能綁 Agent");
            if (stage.RequiresApproval && !stage.AgentId.HasValue)
                reasons.Add($"「{stage.Name}」需要同意時必須綁 Agent");
            if (stage.AgentId.HasValue && !agentIds.Contains(stage.AgentId.Value))
                reasons.Add($"「{stage.Name}」的 Agent 必須屬於本專案");
        }
        ValidateTransitions(stages, transitions, reasons);
        foreach (var kind in Enum.GetValues<ItemKind>()) ValidateKind(kind, stages, transitions, reasons);
        return reasons;
    }

    private static void ValidateTransitions(IReadOnlyList<WorkflowStage> stages,
        IReadOnlyList<WorkflowTransition> transitions, List<string> reasons)
    {
        foreach (var path in transitions)
        {
            var from = stages.FirstOrDefault(s => s.Key == path.FromKey);
            var to = stages.FirstOrDefault(s => s.Key == path.ToKey);
            if (from is null || to is null) reasons.Add("路徑的階段代號必須存在");
            else
            {
                if (from.Kind != to.Kind) reasons.Add("路徑只能連同一種卡片");
                if (from.Key == to.Key) reasons.Add("路徑不能連自己");
            }
        }
    }

    private static void ValidateKind(ItemKind kind, IReadOnlyList<WorkflowStage> stages,
        IReadOnlyList<WorkflowTransition> transitions, List<string> reasons)
    {
        var group = stages.Where(s => s.Kind == kind).ToArray();
        var starts = group.Where(s => s.IsInitial).ToArray();
        if (starts.Length != 1) reasons.Add($"{kind} 必須剛好有一個起點");
        if (!group.Any(s => s.IsTerminal)) reasons.Add($"{kind} 至少要有一個終點");
        if (group.Length > 12) reasons.Add($"{kind} 最多 12 個階段");
        if (group.Select(s => s.Name?.Trim()).Distinct().Count() != group.Length)
            reasons.Add($"{kind} 階段名稱不可重複");
        var reachable = new HashSet<string>(starts.Select(s => s.Key));
        var pending = new Queue<string>(reachable);
        while (pending.TryDequeue(out var key))
        {
            var next = transitions.Where(t => t.FromKey == key && group.Any(s => s.Key == t.ToKey));
            foreach (var path in next)
                if (reachable.Add(path.ToKey)) pending.Enqueue(path.ToKey);
        }
        if (group.Any(s => !reachable.Contains(s.Key))) reasons.Add($"{kind} 每個階段都必須能從起點走到");
        if (!group.Any(s => s.IsTerminal && !s.IsInitial && reachable.Contains(s.Key)))
            reasons.Add($"{kind} 起點必須能走到某個終點");
    }
}
