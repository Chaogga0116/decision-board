using System.ComponentModel.DataAnnotations;
using DecisionBoard.Api.Domain;

namespace DecisionBoard.Api.Controllers.Contracts;

public record Resolution(int KnowledgeId, string Action);

public record AiCredentialRequest([Required] string ApiKey, [Required] string Model);

public record CreateRequest([Required, EnumDataType(typeof(ItemKind))] ItemKind? Kind, [Required, MaxLength(200)]
    string Title, [MaxLength(8000)] string? Description, int? ParentId);

public record EditRequest([Required] int? Version, [Required, MaxLength(200)] string Title, [MaxLength(8000)]
    string? Description);

public record MoveRequest([Required] int? Version, [Required] int? ToStageId);

public record ApproveRequest([Required] int? Version, [Required] List<Resolution> Resolutions);

public record RejectRequest([Required] int? Version, [Required, MaxLength(500)] string Note);

public record AskRequest([Required, MaxLength(500)] string Question);

public record LoginRequest([Required] string UserName, [Required] string Password);

public record WorkflowRequest([Required] int? Version, [Required] List<WorkflowStage> Stages,
    [Required] List<WorkflowTransition> Transitions);

public record AgentRequest([Required, MaxLength(50)] string Name, [Required, MaxLength(4000)] string Instructions,
    bool AllowCreateTasks, [Required] List<int> SkillIds);

public record SkillRequest([Required, MaxLength(50)] string Name, [Required, MaxLength(4000)] string Instructions);

public record KnowledgeRequest([Required, MaxLength(200)] string Title,
    [Required, MaxLength(4000)] string Body, int? ResolvesQuestionId);
