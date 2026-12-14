using System.Text.RegularExpressions;
using System.Text;
using System.Text.Json.Serialization;

namespace DecisionBoard.Api.Domain;

public record DecisionDraft(string Title, string Body);
public record TaskDraft(string Title, string Description);
public record Conflict(int KnowledgeId, string Quote, string Explanation);
public record Citation(int KnowledgeId, string Quote);
public record Proposal(string Summary, DecisionDraft Decision, List<TaskDraft> Tasks, List<Conflict> Conflicts, List<string> Questions);
public record Answer(bool Answered, [property: JsonPropertyName("answer")] string AnswerText, List<Citation> Citations)
{
    public static Answer NotFound() => new(false, "查不到", []);
}
public record ProposalInput(WorkItem Item, Agent Agent, IReadOnlyList<KnowledgeEntry> Knowledge);
public record AnswerInput(string Question, IReadOnlyList<KnowledgeEntry> Knowledge);
public interface IAiProvider
{
    string Name { get; }
    Task<Proposal> ProposeAsync(ProposalInput input, CancellationToken cancellationToken);
    Task<Answer> AnswerAsync(AnswerInput input, CancellationToken cancellationToken);
}
public static class TextGrams
{
    public static string[] Split(string text)
    {
        var result = new List<string>();
        var part = new List<string>();
        var previousKind = 0;
        void Flush()
        {
            if (previousKind == 1) result.Add(string.Concat(part).ToLowerInvariant());
            else if (part.Count == 1) result.Add(part[0]);
            else for (var i = 0; i < part.Count - 1; i++) result.Add(part[i] + part[i + 1]);
            part.Clear();
        }
        foreach (var rune in text.EnumerateRunes())
        {
            var n = rune.Value;
            var kind = n is >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x323AF ? 2 :
                n is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' ? 1 : 0;
            if (kind != previousKind || kind == 0) Flush();
            if (kind != 0) part.Add(rune.ToString());
            previousKind = kind;
        }
        Flush();
        return result.Distinct().ToArray();
    }
    public static string[] Question(string text) => Split(Regex.Replace(text,
        "為什麼|為什|什麼|怎麼|可以|是否|請問|當初|多少|哪裡|現在|我們|嗎|呢", " "));
}
public static class ProposalValidator
{
    public static bool Fits(string? text, int limit, bool required = false) => text is not null && text.Length <= limit && (!required || !string.IsNullOrWhiteSpace(text));
    public static bool QuoteValid(int id, string? quote, IReadOnlyList<KnowledgeEntry> knowledge)
    {
        var entry = knowledge.SingleOrDefault(k => k.Id == id);
        var clean = Regex.Replace(quote ?? "", @"\s", "");
        return entry is not null && clean.Length > 0 &&
            (Regex.Replace(entry.Title, @"\s", "").Contains(clean, StringComparison.Ordinal) || Regex.Replace(entry.Body, @"\s", "").Contains(clean, StringComparison.Ordinal));
    }
    public static Proposal Validate(Proposal p, IReadOnlyList<KnowledgeEntry> knowledge, bool allowTasks)
    {
        if (p is null || !Fits(p.Summary, 1000, true) || p.Decision is null || !Fits(p.Decision.Title, 200, true) || !Fits(p.Decision.Body, 4000, true) ||
            p.Tasks is null || p.Conflicts is null || p.Questions is null || p.Tasks.Count > 10 || p.Conflicts.Count > 10 || p.Questions.Count > 10 ||
            p.Tasks.Any(t => t is null || !Fits(t.Title, 200, true) || !Fits(t.Description, 8000)) ||
            p.Conflicts.Any(c => c is null || !Fits(c.Quote, 4000, true) || !Fits(c.Explanation, 1000)) || p.Questions.Any(q => !Fits(q, 500, true)))
            throw new DomainException("ai_invalid_output", 502, "建議格式不符規格");
        return p with { Tasks = allowTasks ? p.Tasks : [], Conflicts = p.Conflicts.Where(c => QuoteValid(c.KnowledgeId, c.Quote, knowledge)).DistinctBy(c => c.KnowledgeId).ToList() };
    }
}
public static class AnswerValidator
{
    public static Answer Validate(Answer a, IReadOnlyList<KnowledgeEntry> knowledge)
    {
        if (a is null || !ProposalValidator.Fits(a.AnswerText, 2000) || a.Citations is null || a.Citations.Count > 10 ||
            a.Citations.Any(c => c is null || !ProposalValidator.Fits(c.Quote, 4000, true)))
            throw new DomainException("ai_invalid_output", 502, "回答格式不符規格");
        var citations = a.Citations.Where(c => ProposalValidator.QuoteValid(c.KnowledgeId, c.Quote, knowledge)).DistinctBy(c => c.KnowledgeId).ToList();
        return a.Answered && citations.Count > 0 && !string.IsNullOrWhiteSpace(a.AnswerText) ? a with { Citations = citations } : Answer.NotFound();
    }
}
