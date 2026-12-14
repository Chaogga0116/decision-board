using System.Text.Json.Serialization;

namespace DecisionBoard.Api.Domain;

public record DecisionDraft(string Title, string Body);

public record TaskDraft(string Title, string Description);

public record Conflict(int KnowledgeId, string Quote, string Explanation);

public record Citation(int KnowledgeId, string Quote);

public record Proposal(string Summary, DecisionDraft Decision, List<TaskDraft> Tasks, List<Conflict> Conflicts,
    List<string> Questions);

// AI 回的核對結果；不通過時每一項都要附決定的原文。
public record Review(bool Passed, string Summary, List<Conflict> Findings);

// 保存的檢查報告，CheckedIds 由伺服器填入這次實際核對的決定。
public record ReviewReport(bool Passed, string Summary, List<Conflict> Findings, List<int> CheckedIds);

public record Answer(bool Answered, [property: JsonPropertyName("answer")] string AnswerText, List<Citation> Citations)
{
    public static Answer NotFound() => new(false, "查不到", []);
}

public record ProposalInput(WorkItem Item, Agent Agent, IReadOnlyList<KnowledgeEntry> Knowledge);

public record ReviewInput(WorkItem Item, string? ParentTitle, string Note, Agent Agent,
    IReadOnlyList<KnowledgeEntry> Knowledge);

public record AnswerInput(string Question, IReadOnlyList<KnowledgeEntry> Knowledge);

public interface IAiProvider
{
    string Name { get; }

    string? Model => null;

    Task<Proposal> ProposeAsync(ProposalInput input, CancellationToken cancellationToken);

    Task<Review> ReviewAsync(ReviewInput input, CancellationToken cancellationToken);

    Task<Answer> AnswerAsync(AnswerInput input, CancellationToken cancellationToken);
}
