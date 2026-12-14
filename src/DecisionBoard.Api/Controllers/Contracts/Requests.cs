using System.ComponentModel.DataAnnotations;
using DecisionBoard.Api.Domain;

namespace DecisionBoard.Api.Controllers.Contracts;

public record Resolution(int KnowledgeId, string Action);

public record AiCredentialRequest([Required] string ApiKey, [Required] string Model);

public record CreateRequest([Required, EnumDataType(typeof(ItemKind))] ItemKind? Kind, [Required, MaxLength(200)]
    string Title, [MaxLength(8000)] string? Description, int? ParentId);

public record EditRequest([Required] int? Version, [Required, MaxLength(200)] string Title, [MaxLength(8000)]
    string? Description);

// assigneeId 不給就維持原本的人，0 代表改成未指派；note 是送檢查時寫的「這次做了什麼」。
public record MoveRequest([Required] int? Version, [Required] int? ToStageId, int? AssigneeId = null,
    bool SplitTasks = true, [MaxLength(2000)] string? Note = null);

// tasks 是要建立的建議序號（從 0 開始），不給就全部建立。
public record ApproveRequest([Required] int? Version, [Required] List<Resolution> Resolutions,
    List<int>? Tasks = null);

public record RejectRequest([Required] int? Version, [Required, MaxLength(500)] string Note);

public record AskRequest([Required, MaxLength(500)] string Question);

public record LoginRequest([Required] string UserName, [Required] string Password);

public record WorkflowRequest([Required] int? Version, [Required] List<WorkflowStage> Stages,
    [Required] List<WorkflowTransition> Transitions);

public record AgentRequest([Required, MaxLength(50)] string Name, [Required, MaxLength(4000)] string Instructions,
    bool AllowCreateTasks, [Required] List<int> SkillIds,
    [EnumDataType(typeof(AgentMode))] AgentMode Mode = AgentMode.Plan);

public record SkillRequest([Required, MaxLength(50)] string Name, [Required, MaxLength(4000)] string Instructions);

public record KnowledgeRequest([Required, MaxLength(200)] string Title,
    [Required, MaxLength(4000)] string Body, int? ResolvesQuestionId);
