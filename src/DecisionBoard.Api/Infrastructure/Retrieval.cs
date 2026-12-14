using DecisionBoard.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Infrastructure;

public class Retrieval(BoardDb db)
{
    public Task Index(KnowledgeEntry entry) => db.Database.ExecuteSqlInterpolatedAsync(
        $"INSERT OR REPLACE INTO knowledge_fts(rowid, project_id, grams) VALUES ({entry.Id}, {entry.ProjectId}, {string.Join(' ', TextGrams.Split(entry.Title + " " + entry.Body))})");
    public async Task<List<KnowledgeEntry>> Search(int projectId, string[] grams)
    {
        if (grams.Length == 0) return [];
        var query = string.Join(" OR ", grams.Distinct().Select(g => "\"" + g.Replace("\"", "\"\"") + "\""));
        var ids = await db.Database.SqlQuery<int>($"SELECT rowid AS Value FROM knowledge_fts WHERE knowledge_fts MATCH {query} AND project_id = {projectId} ORDER BY bm25(knowledge_fts) LIMIT 6").ToListAsync();
        var hits = await db.KnowledgeEntries.AsNoTracking().Where(k => k.ProjectId == projectId && ids.Contains(k.Id)).ToListAsync();
        var relatedIds = hits.Where(k => k.SupersededById.HasValue).Select(k => k.SupersededById!.Value).ToArray();
        var related = await db.KnowledgeEntries.AsNoTracking().Where(k => k.ProjectId == projectId && (relatedIds.Contains(k.Id) || (k.SupersededById.HasValue && ids.Contains(k.SupersededById.Value)))).ToListAsync();
        return hits.OrderBy(k => ids.IndexOf(k.Id)).Concat(related).DistinctBy(k => k.Id).ToList();
    }
}
