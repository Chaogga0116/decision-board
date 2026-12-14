using System.Text.Json.Serialization;

namespace DecisionBoard.Api.Domain;

public record DecisionDraft(string Title, string Body);

public record TaskDraft(string Title, string Description);

public record Conflict(int KnowledgeId, string Quote, string Explanation);

public record Citation(int KnowledgeId, string Quote);

public record Proposal(string Summary, DecisionDraft Decision, List<TaskDraft> Tasks, List<Conflict> Conflicts,
    List<string> Questions);

public record Answer(bool Answered, [property: JsonPropertyName("answer")] string AnswerText, List<Citation> Citations)
{
    public static Answer NotFound() => new(false, "查不到", []);
}

public record ProposalInput(WorkItem Item, Agent Agent, IReadOnlyList<KnowledgeEntry> Knowledge);

public record AnswerInput(string Question, IReadOnlyList<KnowledgeEntry> Knowledge);

public interface IAiProvider
{
    string Name { get; }

    string? Model => null;

    Task<Proposal> ProposeAsync(ProposalInput input, CancellationToken cancellationToken);

    Task<Answer> AnswerAsync(AnswerInput input, CancellationToken cancellationToken);
}
