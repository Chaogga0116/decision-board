namespace DecisionBoard.Api.Domain;

public static class AnswerValidator
{
    public static Answer Validate(Answer answer, IReadOnlyList<KnowledgeEntry> knowledge)
    {
        // BR-12：回答可能包含決定全文與多版沿革，長度上限隨本次提供的決定總長度計算。
        var answerLimit = Math.Max(2000,
            knowledge.Sum(entry => entry.Title.Length + entry.Body.Length + 50) + 100);
        if (answer is null || !ProposalValidator.Fits(answer.AnswerText, answerLimit) || answer.Citations is null ||
            answer.Citations.Count > knowledge.Count ||
            answer.Citations.Any(citation => citation is null || !ProposalValidator.Fits(citation.Quote, 4000, true)))
            throw new DomainException(ErrorCodes.AiInvalidOutput, 502, "回答格式不符規格");
        var citations = answer.Citations
            .Where(citation => ProposalValidator.QuoteValid(citation.KnowledgeId, citation.Quote, knowledge))
            .DistinctBy(citation => citation.KnowledgeId)
            .ToList();
        if (!answer.Answered || citations.Count == 0 || string.IsNullOrWhiteSpace(answer.AnswerText))
            return Answer.NotFound();
        return answer with { Citations = citations };
    }
}
