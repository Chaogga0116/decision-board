using System.Text.RegularExpressions;

namespace DecisionBoard.Api.Domain;

public static class ProposalValidator
{
    public static bool Fits(string? text, int limit, bool required = false) =>
        text is not null && text.Length <= limit && (!required || !string.IsNullOrWhiteSpace(text));

    public static bool QuoteValid(int knowledgeId, string? quote, IReadOnlyList<KnowledgeEntry> knowledge)
    {
        var entry = knowledge.SingleOrDefault(entry => entry.Id == knowledgeId);
        var clean = Regex.Replace(quote ?? "", @"\s", "");
        return entry is not null && clean.Length > 0 &&
            (Regex.Replace(entry.Title, @"\s", "").Contains(clean, StringComparison.Ordinal) ||
             Regex.Replace(entry.Body, @"\s", "").Contains(clean, StringComparison.Ordinal));
    }

    public static Proposal Validate(Proposal proposal, IReadOnlyList<KnowledgeEntry> knowledge, bool allowTasks)
    {
        ValidateFields(proposal);
        var conflicts = proposal.Conflicts
            .Where(conflict => QuoteValid(conflict.KnowledgeId, conflict.Quote, knowledge))
            // 已被取代的決定無法再取代，保留衝突會讓核准永遠被判為過期。
            .Where(conflict => knowledge.Any(entry =>
                entry.Id == conflict.KnowledgeId && entry.SupersededById is null))
            .DistinctBy(conflict => conflict.KnowledgeId)
            .ToList();
        return proposal with { Tasks = allowTasks ? proposal.Tasks : [], Conflicts = conflicts };
    }

    private static void ValidateFields(Proposal proposal)
    {
        if (proposal is null || !Fits(proposal.Summary, 1000, true) || proposal.Decision is null ||
            !Fits(proposal.Decision.Title, 200, true) || !Fits(proposal.Decision.Body, 4000, true) ||
            proposal.Tasks is null || proposal.Conflicts is null || proposal.Questions is null ||
            proposal.Tasks.Count > 10 || proposal.Conflicts.Count > 10 || proposal.Questions.Count > 10 ||
            proposal.Tasks.Any(task =>
                task is null || !Fits(task.Title, 200, true) || !Fits(task.Description, 8000)) ||
            proposal.Conflicts.Any(conflict => conflict is null || !Fits(conflict.Quote, 4000, true) ||
                !Fits(conflict.Explanation, 1000)) || proposal.Questions.Any(question => !Fits(question, 500, true)))
            throw new DomainException(ErrorCodes.AiInvalidOutput, 502, "建議格式不符規格");
    }
}
