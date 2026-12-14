using DecisionBoard.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Infrastructure;

// 以專案內關鍵字檢索決定，再補齊取代鏈，讓問答能分辨現況與歷史。
public class Retrieval(BoardDb db)
{
    public Task IndexAsync(KnowledgeEntry entry)
    {
        var grams = string.Join(' ', TextGrams.Split(entry.Title + " " + entry.Body));
        return db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT OR REPLACE INTO knowledge_fts(rowid, project_id, grams)
            VALUES ({entry.Id}, {entry.ProjectId}, {grams})
            """);
    }

    public async Task<List<KnowledgeEntry>> SearchAsync(int projectId, string[] grams)
    {
        if (grams.Length == 0) return [];
        var terms = grams.Distinct().Select(gram => "\"" + gram.Replace("\"", "\"\"") + "\"");
        var query = string.Join(" OR ", terms);
        var ids = await db.Database.SqlQuery<int>($"""
            SELECT rowid AS Value FROM knowledge_fts
            WHERE knowledge_fts MATCH {query} AND project_id = {projectId}
            ORDER BY bm25(knowledge_fts) LIMIT 6
            """).ToListAsync();
        var hits = await db.KnowledgeEntries
            .AsNoTracking()
            .Where(entry => entry.ProjectId == projectId && ids.Contains(entry.Id))
            .ToListAsync();
        var entries = await ExpandChainsAsync(projectId, hits);
        foreach (var entry in entries)
            entry.SearchOverlap = TextGrams.Split(entry.Title + " " + entry.Body).Intersect(grams).Count();
        var selected = entries.Count > 20
            ? entries
                .OrderBy(entry => entry.SupersededById.HasValue)
                .ThenByDescending(entry => entry.DecidedAt)
                .ThenByDescending(entry => entry.Id)
                .Take(20)
                .ToList()
            : entries;
        return OrderResults(ids, entries, selected);
    }

    private static List<KnowledgeEntry> OrderResults(
        List<int> ids, List<KnowledgeEntry> entries, List<KnowledgeEntry> selected)
    {
        var all = entries.ToDictionary(entry => entry.Id);
        var kept = selected.Select(entry => entry.Id).ToHashSet();
        foreach (var omitted in entries.Where(entry => !kept.Contains(entry.Id)))
        {
            var current = FindCurrent(omitted, all);
            // 上限捨去舊版時，仍保留整條鏈中最高的相關程度。
            current.SearchOverlap = Math.Max(current.SearchOverlap, omitted.SearchOverlap);
        }
        var ranked = new List<KnowledgeEntry>();
        foreach (var id in ids)
        {
            if (!all.TryGetValue(id, out var entry)) continue;
            if (!kept.Contains(entry.Id))
                entry = FindCurrent(entry, all);
            if (kept.Contains(entry.Id)) ranked.Add(entry);
        }
        return ranked
            .Concat(selected)
            .DistinctBy(entry => entry.Id)
            .ToList();
    }

    private static KnowledgeEntry FindCurrent(KnowledgeEntry entry, Dictionary<int, KnowledgeEntry> all)
    {
        var visited = new HashSet<int>();
        while (entry.SupersededById is int next && visited.Add(entry.Id) && all.TryGetValue(next, out var newer))
            entry = newer;
        return entry;
    }

    private async Task<List<KnowledgeEntry>> ExpandChainsAsync(int projectId, List<KnowledgeEntry> hits)
    {
        var visited = hits.ToDictionary(entry => entry.Id);
        var frontier = hits;
        // BR-12：從命中往兩端走到底，避免中間版本被誤認成現況。
        while (frontier.Count > 0)
        {
            var frontierIds = frontier.Select(entry => entry.Id).ToArray();
            var newerIds = frontier
                .Where(entry => entry.SupersededById.HasValue)
                .Select(entry => entry.SupersededById!.Value)
                .ToArray();
            var related = await db.KnowledgeEntries
                .AsNoTracking()
                .Where(entry => entry.ProjectId == projectId &&
                    (newerIds.Contains(entry.Id) ||
                     (entry.SupersededById.HasValue && frontierIds.Contains(entry.SupersededById.Value))))
                .ToListAsync();
            frontier = related.Where(entry => visited.TryAdd(entry.Id, entry)).ToList();
        }
        return visited.Values.ToList();
    }
}
