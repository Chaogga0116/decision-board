namespace DecisionBoard.Api.Domain;

public record WorkflowStage(string Key, int? Id, ItemKind Kind, string Name, int Order,
    bool IsInitial, bool IsTerminal, int? AgentId, bool RequiresApproval);

public record WorkflowTransition(string FromKey, string ToKey);

// 檢查整份流程的階段、順序與路徑，收集所有原因供管理者一次修正。
public static class WorkflowValidator
{
    public static List<string> Validate(IReadOnlyList<WorkflowStage> stages,
        IReadOnlyList<WorkflowTransition> transitions, IReadOnlyList<Stage> existing, IReadOnlySet<int> agentIds,
        IReadOnlySet<int>? reviewerIds = null)
    {
        var reasons = new List<string>();
        // BR-13：先排除空白項目，後續檢查才能安全收集其他違規原因。
        if (stages.Any(stage => stage is null)) reasons.Add("階段清單有空白項目");
        if (transitions.Any(path => path is null)) reasons.Add("路徑清單有空白項目");
        stages = stages.Where(stage => stage is not null).ToArray();
        transitions = transitions.Where(path => path is not null).ToArray();
        if (stages.Any(stage => string.IsNullOrWhiteSpace(stage.Key)) ||
            stages.Select(stage => stage.Key).Distinct().Count() != stages.Count)
            reasons.Add("階段代號不得空白或重複");
        var ids = stages.Where(stage => stage.Id.HasValue).Select(stage => stage.Id!.Value).ToArray();
        if (ids.Distinct().Count() != ids.Length) reasons.Add("同一階段編號不可重複使用");
        foreach (var stage in stages) ValidateStage(stage, existing, agentIds, reasons);
        // BR-13：剛建立的卡片還沒有做的內容，起點沒有東西可以核對。
        foreach (var stage in stages.Where(stage => stage.IsInitial && stage.AgentId.HasValue &&
            reviewerIds?.Contains(stage.AgentId.Value) == true))
            reasons.Add($"起點「{stage.Name}」不能綁核對決定的 Agent");
        ValidateTransitions(stages, transitions, reasons);
        foreach (var kind in Enum.GetValues<ItemKind>()) ValidateKind(kind, stages, transitions, reasons);
        return reasons;
    }

    private static void ValidateStage(WorkflowStage stage, IReadOnlyList<Stage> existing,
        IReadOnlySet<int> agentIds, List<string> reasons)
    {
        // BR-13：階段只能使用本專案的設定，且終點不能再要求 Agent 分析。
        if (!Enum.IsDefined(stage.Kind)) reasons.Add("卡片種類必須是 Story 或 Task");
        if (stage.Id.HasValue && !existing.Any(saved => saved.Id == stage.Id && saved.Kind == stage.Kind))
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

    private static void ValidateTransitions(IReadOnlyList<WorkflowStage> stages,
        IReadOnlyList<WorkflowTransition> transitions, List<string> reasons)
    {
        // BR-13：路徑只能連不同的同類卡片階段。
        foreach (var path in transitions)
        {
            var from = stages.FirstOrDefault(stage => stage.Key == path.FromKey);
            var to = stages.FirstOrDefault(stage => stage.Key == path.ToKey);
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
        var group = stages.Where(stage => stage.Kind == kind).ToArray();
        var starts = group.Where(stage => stage.IsInitial).ToArray();
        if (starts.Length != 1) reasons.Add($"{kind} 必須剛好有一個起點");
        if (!group.Any(stage => stage.IsTerminal)) reasons.Add($"{kind} 至少要有一個終點");
        if (group.Length > 12) reasons.Add($"{kind} 最多 12 個階段");
        if (group.Select(stage => stage.Name?.Trim()).Distinct().Count() != group.Length)
            reasons.Add($"{kind} 階段名稱不可重複");
        ValidateOrder(kind, group, reasons);
        // BR-13：用路徑走訪檢查可達性，允許往回走但不能留有孤立階段。
        var reachable = new HashSet<string>(starts.Select(stage => stage.Key));
        var pending = new Queue<string>(reachable);
        while (pending.TryDequeue(out var key))
        {
            var next = transitions
                .Where(path => path.FromKey == key && group.Any(stage => stage.Key == path.ToKey));
            foreach (var path in next)
                if (reachable.Add(path.ToKey)) pending.Enqueue(path.ToKey);
        }
        if (group.Any(stage => !reachable.Contains(stage.Key))) reasons.Add($"{kind} 每個階段都必須能從起點走到");
        if (!group.Any(stage => stage.IsTerminal && !stage.IsInitial && reachable.Contains(stage.Key)))
            reasons.Add($"{kind} 起點必須能走到某個終點");
    }

    private static void ValidateOrder(ItemKind kind, WorkflowStage[] stages, List<string> reasons)
    {
        // BR-13：移動以順序判斷往後，順序必須明確才能守住同意要求。
        if (stages.Select(stage => stage.Order).Distinct().Count() != stages.Length)
            reasons.Add($"{kind} 階段順序不可重複");
        if (stages.Any(start => start.IsInitial &&
            stages.Any(stage => stage.Key != start.Key && stage.Order <= start.Order)))
            reasons.Add($"{kind} 起點必須排最前");
        if (stages.Any(end => end.IsTerminal &&
            stages.Any(stage => !stage.IsTerminal && stage.Order >= end.Order)))
            reasons.Add($"{kind} 終點必須排在所有非終點之後");
    }
}
