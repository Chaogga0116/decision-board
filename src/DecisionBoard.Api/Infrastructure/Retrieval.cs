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
        if (entries.Count > 20)
        {
            return entries
                .OrderBy(entry => entry.SupersededById.HasValue)
                .ThenByDescending(entry => entry.DecidedAt)
                .ThenByDescending(entry => entry.Id)
                .Take(20)
                .ToList();
        }
        return hits
            .OrderBy(entry => ids.IndexOf(entry.Id))
            .Concat(entries)
            .DistinctBy(entry => entry.Id)
            .ToList();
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
