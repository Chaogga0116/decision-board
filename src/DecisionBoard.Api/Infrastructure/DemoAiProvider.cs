using System.Text.RegularExpressions;
using DecisionBoard.Api.Domain;

namespace DecisionBoard.Api.Infrastructure;

// 以固定規則示範建議與問答，回答只使用這次提供的決定。
public class DemoAiProvider : IAiProvider
{
    public string Name => "demo";

    private static string FirstSentence(string text) => Regex.Split(text, @"[。！？\r\n]")
        .FirstOrDefault(sentence => !string.IsNullOrWhiteSpace(sentence)) ?? text;

    // 真的 AI 會依字數上限改寫；示範模式只能截短，並明講內容不完整。
    private static string Clip(string text, int limit)
    {
        const string note = "……（示範模式只取前段）";
        return text.Length <= limit ? text : text[..(limit - note.Length)] + note;
    }

    public Task<Proposal> ProposeAsync(ProposalInput input, CancellationToken cancellationToken)
    {
        var item = input.Item;
        var tasks = item.Description.Split('\n')
            .Where(line => line.StartsWith("- ", StringComparison.Ordinal))
            .Select(line => new TaskDraft(Clip(line[2..].Trim(), 200), ""))
            .Where(task => task.Title.Length > 0)
            .Take(10)
            .ToList();
        if (tasks.Count == 0) tasks.Add(new(item.Title, ""));
        var conflicts = FindConflicts(item.Title + " " + item.Description, input.Knowledge,
            "這項需求可能改變既有的限制，請確認是否取代。");
        var summary = Clip(item.Title + "：" + item.Description.Split('\n')[0], 1000);
        var body = string.IsNullOrWhiteSpace(item.Description) ? item.Title : Clip(item.Description, 4000);
        return Task.FromResult(new Proposal(summary, new(item.Title, body), tasks, conflicts, []));
    }

    // 示範模式的檢查只有兩條固定規則：碰到仍有效的限制，或自己寫明沒做決定要求的事。
    public Task<Review> ReviewAsync(ReviewInput input, CancellationToken cancellationToken)
    {
        var current = input.Knowledge.Where(entry => entry.SupersededById is null).ToList();
        var findings = FindConflicts($"{input.Item.Title} {input.Item.Description} {input.Note}", current,
                "這張卡做的事碰到這筆仍有效的決定。要嘛改做法，要嘛先改決定。")
            .Concat(FindSkipped(input.Note, current))
            .DistinctBy(finding => finding.KnowledgeId)
            .Take(10)
            .ToList();
        var summary = findings.Count > 0
            ? $"有 {findings.Count} 項和目前的決定不符，先退回處理。"
            : $"比對了 {current.Count} 筆相關的決定，沒有發現不符。";
        return Task.FromResult(new Review(findings.Count == 0, summary, findings));
    }

    private static IEnumerable<Conflict> FindSkipped(string note, List<KnowledgeEntry> current)
    {
        foreach (var skipped in Regex.Split(note, @"[，。！？；\r\n]")
            .Where(part => Regex.IsMatch(part, "還沒|沒有|沒做|先不|未完成|未做|略過|跳過")))
        {
            var grams = TextGrams.Split(skipped);
            foreach (var entry in current)
            {
                var sentence = Regex.Split(entry.Body, @"(?<=[。！？])|[\r\n]")
                    .FirstOrDefault(sentence => TextGrams.Split(sentence).Intersect(grams).Count() >= 3);
                if (sentence is not null)
                    yield return new(entry.Id, sentence, $"決定要求做這件事，但這次寫了「{skipped.Trim()}」。");
            }
        }
    }

    private static List<Conflict> FindConflicts(
        string text, IEnumerable<KnowledgeEntry> knowledge, string explanation)
    {
        var grams = TextGrams.Split(text);
        var conflicts = new List<Conflict>();
        foreach (var entry in knowledge.Where(entry => entry.SupersededById is null))
        {
            var sentence = Regex.Split(entry.Body, @"(?<=[。！？])|[\r\n]")
                .FirstOrDefault(sentence => Regex.IsMatch(sentence, "不做|只做|僅|只支援|暫不|不支援|不提供"));
            var overlap = TextGrams.Split(entry.Title + " " + entry.Body + " " + entry.RelatedQuestion)
                .Intersect(grams)
                .Count();
            if (sentence is not null && overlap >= 3)
                conflicts.Add(new(entry.Id, sentence, explanation));
        }
        return conflicts;
    }

    public Task<Answer> AnswerAsync(AnswerInput input, CancellationToken cancellationToken)
    {
        var first = input.Knowledge.FirstOrDefault();
        if (first is null) return Task.FromResult(Answer.NotFound());
        var chain = FindChain(first, input.Knowledge);
        var grams = TextGrams.Question(input.Question);
        var overlap = chain.Max(entry =>
            TextGrams.Split(entry.Title + " " + entry.Body + " " + entry.RelatedQuestion).Intersect(grams).Count());
        // BR-12：舊版命中後即使新版改用不同用詞，仍沿取代關係回答現況。
        if (overlap < 2) return Task.FromResult(Answer.NotFound());
        var current = chain.SingleOrDefault(entry => entry.SupersededById is null);
        if (current is null) return Task.FromResult(Answer.NotFound());
        if (chain.Count == 1)
            return Task.FromResult(new Answer(true, first.Title + "。" + first.Body,
                [new(first.Id, FirstSentence(first.Body))]));
        return Task.FromResult(FormatHistory(current, chain));
    }

    private static List<KnowledgeEntry> FindChain(KnowledgeEntry first, IReadOnlyList<KnowledgeEntry> knowledge)
    {
        var chain = new List<KnowledgeEntry> { first };
        var visited = new HashSet<int> { first.Id };
        for (var index = 0; index < chain.Count; index++)
        {
            var entry = chain[index];
            var relatedEntries = knowledge.Where(candidate => candidate.ProjectId == first.ProjectId &&
                (candidate.Id == entry.SupersededById || candidate.SupersededById == entry.Id));
            foreach (var related in relatedEntries)
                if (visited.Add(related.Id)) chain.Add(related);
        }
        return chain;
    }

    private static Answer FormatHistory(KnowledgeEntry current, List<KnowledgeEntry> chain)
    {
        var history = chain
            .Where(entry => entry.Id != current.Id)
            .OrderBy(entry => entry.DecidedAt)
            .ThenBy(entry => entry.Id)
            .ToList();
        var lines = history.Select(entry =>
            $"- {entry.DecidedAt.AddHours(8):yyyy-MM-dd}「{entry.Title}」：{FirstSentence(entry.Body)}");
        var answer = $"目前的決定是「{current.Title}」：{current.Body}\n先前的決定（由舊到新）：\n" +
            string.Join('\n', lines);
        var citations = new[] { current }
            .Concat(history)
            .Select(entry => new Citation(entry.Id, FirstSentence(entry.Body)))
            .ToList();
        return new(true, answer, citations);
    }
}
