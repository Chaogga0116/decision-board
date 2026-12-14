using DecisionBoard.Api.Domain;
using System.Text.RegularExpressions;

namespace DecisionBoard.Api.Infrastructure;

public class DemoAiProvider : IAiProvider
{
    public string Name => "demo";
    private static string Sentence(string text) => Regex.Split(text, @"[。！？\r\n]").FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? text;
    public Task<Proposal> ProposeAsync(ProposalInput input, CancellationToken cancellationToken)
    {
        var item = input.Item;
        var grams = TextGrams.Split(item.Title + " " + item.Description);
        var tasks = item.Description.Split('\n').Where(l => l.StartsWith("- ", StringComparison.Ordinal)).Select(l => new TaskDraft(l[2..].Trim(), "")).ToList();
        if (tasks.Count == 0) tasks.Add(new(item.Title, ""));
        var conflicts = new List<Conflict>();
        foreach (var k in input.Knowledge.Where(k => k.SupersededById is null))
        {
            var sentence = Regex.Split(k.Body, @"(?<=[。！？])|[\r\n]").FirstOrDefault(s => Regex.IsMatch(s, "不做|只做|僅|只支援|暫不|不支援|不提供"));
            if (sentence is not null && TextGrams.Split(k.Title + " " + k.Body).Intersect(grams).Count() >= 3)
                conflicts.Add(new(k.Id, sentence, "這項需求可能改變既有的限制，請確認是否取代。"));
        }
        return Task.FromResult(new Proposal(item.Title + "：" + item.Description.Split('\n')[0], new(item.Title, item.Description), tasks, conflicts, []));
    }
    public Task<Answer> AnswerAsync(AnswerInput input, CancellationToken cancellationToken)
    {
        var first = input.Knowledge.FirstOrDefault();
        if (first is null || TextGrams.Split(first.Title + " " + first.Body).Intersect(TextGrams.Question(input.Question)).Count() < 2)
            return Task.FromResult(Answer.NotFound());
        var old = first.SupersededById.HasValue ? first : input.Knowledge.FirstOrDefault(k => k.SupersededById == first.Id);
        var newer = old is null ? null : input.Knowledge.SingleOrDefault(k => k.Id == old.SupersededById);
        return Task.FromResult(old is not null && newer is not null
            ? new Answer(true, $"原本：{old.Title}。{old.Body}；後來改為：{newer.Title}。{newer.Body}", [new(old.Id, Sentence(old.Body)), new(newer.Id, Sentence(newer.Body))])
            : new Answer(true, first.Title + "。" + first.Body, [new(first.Id, Sentence(first.Body))]));
    }
}
