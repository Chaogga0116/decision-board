namespace DecisionBoard.Api.Domain;

public static class AnswerValidator
{
    public static Answer Validate(Answer answer, IReadOnlyList<KnowledgeEntry> knowledge)
    {
        // BR-12：歷史回答會包含多版原文，長度上限隨本次提供的決定總長度計算。
        var answerLimit = knowledge.Any(entry => entry.SupersededById.HasValue)
            ? Math.Max(2000, knowledge.Sum(entry => entry.Title.Length + entry.Body.Length + 50) + 100)
            : 2000;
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
