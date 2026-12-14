using System.ComponentModel.DataAnnotations;
using DecisionBoard.Api.Domain;

namespace DecisionBoard.Api.Controllers.Contracts;

public record Resolution(int KnowledgeId, string Action);

public record CreateRequest([Required, EnumDataType(typeof(ItemKind))] ItemKind? Kind, [Required, MaxLength(200)]
    string Title, [MaxLength(8000)] string? Description, int? ParentId);

public record EditRequest([Required] int? Version, [Required, MaxLength(200)] string Title, [MaxLength(8000)]
    string? Description);

public record MoveRequest([Required] int? Version, [Required] int? ToStageId);

public record ApproveRequest([Required] int? Version, [Required] List<Resolution> Resolutions);

public record RejectRequest([Required] int? Version, [Required, MaxLength(500)] string Note);

public record AskRequest([Required, MaxLength(500)] string Question);

public record LoginRequest([Required] string UserName, [Required] string Password);
