using System.Text.Json;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Application;

namespace DecisionBoard.Api.Controllers.Contracts;

public record UserResponse(
    int Id,
    string UserName,
    string DisplayName)
{
    public static UserResponse From(User entity) => new(
            entity.Id,
            entity.UserName,
            entity.DisplayName);
}

public record StageResponse(
    int Id,
    int ProjectId,
    ItemKind Kind,
    string Name,
    int Order,
    bool IsInitial,
    bool IsTerminal,
    int? AgentId,
    bool RequiresApproval)
{
    public static StageResponse From(Stage entity) => new(
            entity.Id,
            entity.ProjectId,
            entity.Kind,
            entity.Name,
            entity.Order,
            entity.IsInitial,
            entity.IsTerminal,
            entity.AgentId,
            entity.RequiresApproval);
}

public record StageTransitionResponse(
    int FromStageId,
    int ToStageId)
{
    public static StageTransitionResponse From(StageTransition entity) => new(
            entity.FromStageId,
            entity.ToStageId);
}

public record WorkItemResponse(
    int Id,
    int ProjectId,
    int Number,
    ItemKind Kind,
    int? ParentId,
    string Title,
    string Description,
    int StageId,
    int ContentVersion,
    int Version,
    int CreatedById,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    int? AssigneeId = null)
{
    public static WorkItemResponse From(WorkItem entity) => new(
            entity.Id,
            entity.ProjectId,
            entity.Number,
            entity.Kind,
            entity.ParentId,
            entity.Title,
            entity.Description,
            entity.StageId,
            entity.ContentVersion,
            entity.Version,
            entity.CreatedById,
            entity.CreatedAt,
            entity.UpdatedAt,
            entity.AssigneeId);
}

public record KnowledgeEntryResponse(
    int Id,
    int ProjectId,
    string Title,
    string Body,
    int? SourceWorkItemId,
    int DecidedById,
    DateTime DecidedAt,
    int? SupersededById,
    string DecidedBy,
    int? SourceWorkItemNumber,
    string? RelatedQuestion)
{
    public static KnowledgeEntryResponse From(
        KnowledgeEntry entity, string decidedBy, int? sourceWorkItemNumber) => new(
            entity.Id,
            entity.ProjectId,
            entity.Title,
            entity.Body,
            entity.SourceWorkItemId,
            entity.DecidedById,
            entity.DecidedAt,
            entity.SupersededById,
            decidedBy,
            sourceWorkItemNumber,
            entity.RelatedQuestion);
}

public record AiRunResponse(
    int Id,
    int ProjectId,
    int WorkItemId,
    int StageId,
    int AgentId,
    AgentMode Mode,
    int ContentVersion,
    RunStatus Status,
    string? ErrorCode,
    string Provider,
    DateTime CreatedAt,
    int? DecidedById,
    DateTime? DecidedAt,
    string? RejectionNote,
    Proposal? Proposal,
    string? Model = null,
    bool SplitTasks = true,
    string? Note = null,
    ReviewReport? Review = null,
    int? MovedToStageId = null)
{
    public static AiRunResponse From(AiRun entity) => new(
            entity.Id,
            entity.ProjectId,
            entity.WorkItemId,
            entity.StageId,
            entity.AgentId,
            entity.Mode,
            entity.ContentVersion,
            entity.Status,
            entity.ErrorCode,
            entity.Provider,
            entity.CreatedAt,
            entity.DecidedById,
            entity.DecidedAt,
            entity.RejectionNote,
            entity.ProposalJson is null ? null :
            JsonSerializer.Deserialize<Proposal>(entity.ProposalJson, ApiJson.Json), entity.Model,
            entity.SplitTasks, entity.Note,
            entity.ReviewJson is null ? null :
            JsonSerializer.Deserialize<ReviewReport>(entity.ReviewJson, ApiJson.Json), entity.MovedToStageId);
}

public record ProjectResponse(int Id, string Name, Role Role);

public record MessageResponse(string Message);

// 卡片在目前階段、目前內容版本的最新一筆 AI 工作狀態，供看板在卡片下方顯示進度與清單摘要。
public record LatestRunResponse(int WorkItemId, RunStatus Status, int RunId, AgentMode Mode,
    DateTime CreatedAt, string? ErrorCode, string Provider, int Tasks, int Conflicts);

// 卡片因核對結果移到目前階段時，附上那次的結果。
public record LatestReviewResponse(int WorkItemId, int RunId, bool Passed, int Findings);

public record BoardMemberResponse(int Id, string DisplayName, Role Role);

public record BoardAgentResponse(int Id, string Name, AgentMode Mode);

public record BoardResponse(
    List<StageResponse> Stages,
    List<StageTransitionResponse> Transitions,
    List<WorkItemResponse> WorkItems,
    List<LatestRunResponse> LatestRuns,
    List<LatestReviewResponse> Reviews,
    List<BoardMemberResponse> Members,
    List<BoardAgentResponse> Agents);

public record WorkItemDetailResponse : WorkItemResponse
{
    public WorkItemDetailResponse(WorkItemResponse item, List<AiRunResponse> runs, List<WorkItemResponse> children)
            : base(item)
    {
        Runs = runs;
        Children = children;
    }

    public List<AiRunResponse> Runs { get; }

    public List<WorkItemResponse> Children { get; }
}

public record CitationResponse(
    int KnowledgeId, string Title, string Quote, DateTime DecidedAt,
    string DecidedBy, int? SourceWorkItemNumber, bool IsCurrent);

public record AskResponse(bool Answered, string Answer, List<CitationResponse> Citations,
    string Provider, string? Model = null);

public record AiCredentialResponse(string Provider, string? Model, string? KeyLast4,
    DateTime? UpdatedAt, string[]? AvailableModels);

public record AiCredentialTestResponse(bool Ok, string? ErrorCode = null);

public record WorkflowResponse(int Version, List<WorkflowStage> Stages, List<WorkflowTransition> Transitions);

public record AgentResponse(int Id, string Name, string Instructions, bool AllowCreateTasks, List<int> SkillIds,
    AgentMode Mode = AgentMode.Plan)
{
    public static AgentResponse From(Agent agent) => new(agent.Id, agent.Name, agent.Instructions,
        agent.AllowCreateTasks, agent.Skills.OrderBy(s => s.Id).Select(s => s.Id).ToList(), agent.Mode);
}

public record SkillResponse(int Id, string Name, string Instructions)
{
    public static SkillResponse From(Skill skill) => new(skill.Id, skill.Name, skill.Instructions);
}

public record KnowledgeGapResponse(int Id, string Question, int Count, DateTime LastAskedAt);
