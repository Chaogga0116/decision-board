namespace DecisionBoard.Api.Domain;

public enum Role
{
    Viewer, Member, Owner
}

public enum ItemKind
{
    Story, Task
}

// 提案：查舊決定、拆 task，由人同意。核對：看做完的內容有沒有照目前的決定，通過往前、不符退回。
public enum AgentMode
{
    Plan, Review
}

public enum RunStatus
{
    Queued, Running, AwaitingApproval, Approved, Rejected, Failed, Stale
}

public class User
{
    public int Id { get; set; }

    public string UserName { get; set; } = "";

    public string DisplayName { get; set; } = "";

    public string PasswordHash { get; set; } = "";
}

public class Project
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public int WorkflowVersion { get; set; } = 1;
}

public class ProjectMember
{
    public int ProjectId { get; set; }

    public int UserId { get; set; }

    public Role Role { get; set; }
}

public class Stage
{
    public int Id { get; set; }

    public int ProjectId { get; set; }

    public ItemKind Kind { get; set; }

    public string Name { get; set; } = "";

    public int Order { get; set; }

    public bool IsInitial { get; set; }

    public bool IsTerminal { get; set; }

    public int? AgentId { get; set; }

    public bool RequiresApproval { get; set; }
}

public class StageTransition
{
    public int FromStageId { get; set; }

    public int ToStageId { get; set; }
}

public class Agent
{
    public int Id { get; set; }

    public int ProjectId { get; set; }

    public string Name { get; set; } = "";

    public string Instructions { get; set; } = "";

    public AgentMode Mode { get; set; }

    public bool AllowCreateTasks { get; set; }

    public List<Skill> Skills { get; set; } = [];
}

public class Skill
{
    public int Id { get; set; }

    public int ProjectId { get; set; }

    public string Name { get; set; } = "";

    public string Instructions { get; set; } = "";

    public List<Agent> Agents { get; set; } = [];
}

public class WorkItem
{
    public int Id { get; set; }

    public int ProjectId { get; set; }

    public int Number { get; set; }

    public ItemKind Kind { get; set; }

    public int? ParentId { get; set; }

    public string Title { get; set; } = "";

    public string Description { get; set; } = "";

    public int StageId { get; set; }

    public int? AssigneeId { get; set; }

    public int ContentVersion { get; set; } = 1;

    public int Version { get; set; } = 1;

    public int CreatedById { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class AiRun
{
    public int Id { get; set; }

    public int ProjectId { get; set; }

    public int WorkItemId { get; set; }

    public int StageId { get; set; }

    public int AgentId { get; set; }

    public int ContentVersion { get; set; }

    public RunStatus Status { get; set; } = RunStatus.Queued;

    // 移進來時選「整張直接做」就不拆 task，只核對決定。
    public bool SplitTasks { get; set; } = true;

    // 送核對時寫的「這次做了什麼」，重新核對時沿用。
    public string? Note { get; set; }

    // 工作當時的用途。核對一定有說明；Agent 之後換了用途，舊工作也不會跟著變。
    public AgentMode Mode => Note is null ? AgentMode.Plan : AgentMode.Review;

    public string? ProposalJson { get; set; }

    public string? ReviewJson { get; set; }

    // 核對完自動移到的階段；卡片再移動就清空，看板只顯示還算數的核對結果。
    public int? MovedToStageId { get; set; }

    public string? ErrorCode { get; set; }

    public string Provider { get; set; } = "demo";

    public string? Model { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public int? DecidedById { get; set; }

    public DateTime? DecidedAt { get; set; }

    public string? RejectionNote { get; set; }
}

// 保存專案的加密 AI 憑證，公開回應只能使用末四碼與模型資訊。
public class AiCredential
{
    public int ProjectId { get; set; }

    public string EncryptedKey { get; set; } = "";

    public string KeyLast4 { get; set; } = "";

    public string Model { get; set; } = "";

    public DateTime UpdatedAt { get; set; }

    public int UpdatedById { get; set; }
}

public class KnowledgeEntry
{
    public int Id { get; set; }

    public int ProjectId { get; set; }

    public string Title { get; set; } = "";

    public string Body { get; set; } = "";

    public string? RelatedQuestion { get; set; }

    public int? SourceWorkItemId { get; set; }

    public int DecidedById { get; set; }

    public DateTime DecidedAt { get; set; } = DateTime.UtcNow;

    public int? SupersededById { get; set; }
}

public class QaRecord
{
    public int Id { get; set; }

    public int ProjectId { get; set; }

    public int UserId { get; set; }

    public string Question { get; set; } = "";

    public bool Answered { get; set; }

    public int? ResolvedByKnowledgeId { get; set; }

    public string Answer { get; set; } = "";

    public string CitationsJson { get; set; } = "[]";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
