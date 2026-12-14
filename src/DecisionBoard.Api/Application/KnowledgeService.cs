using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Application;

public class KnowledgeService(BoardDb db, Retrieval retrieval)
{
    public async Task<List<KnowledgeGapResponse>> GapsAsync(int projectId)
    {
        var records = await db.QaRecords.AsNoTracking()
            .Where(q => q.ProjectId == projectId && !q.Answered && q.ResolvedByKnowledgeId == null).ToListAsync();
        return records.GroupBy(q => q.Question.Trim()).Select(group =>
        {
            var latest = group.OrderByDescending(q => q.CreatedAt).ThenByDescending(q => q.Id).First();
            return new KnowledgeGapResponse(latest.Id, group.Key, group.Count(), latest.CreatedAt);
        }).OrderByDescending(g => g.LastAskedAt).ThenByDescending(g => g.Id).Take(50).ToList();
    }

    public async Task<KnowledgeEntryResponse> CreateAsync(int projectId, int userId, KnowledgeRequest request)
    {
        WorkflowRules.ValidateText(request.Title, 200, true);
        WorkflowRules.ValidateText(request.Body, 4000, true);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var question = request.ResolvesQuestionId.HasValue
            ? await db.QaRecords.SingleOrDefaultAsync(q =>
                q.ProjectId == projectId && q.Id == request.ResolvesQuestionId)
                ?? throw new DomainException(ErrorCodes.NotFound, 404, "找不到問題")
            : null;
        var entry = new KnowledgeEntry
        {
            ProjectId = projectId, DecidedById = userId, Title = request.Title.Trim(), Body = request.Body.Trim()
        };
        db.KnowledgeEntries.Add(entry);
        await db.SaveChangesAsync();
        if (question is not null) await ResolveAsync(projectId, question.Question.Trim(), entry.Id);
        await retrieval.IndexAsync(entry);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        var name = await db.Users.Where(u => u.Id == userId).Select(u => u.DisplayName).SingleAsync();
        return KnowledgeEntryResponse.From(entry, name, null);
    }

    private async Task ResolveAsync(int projectId, string question, int knowledgeId)
    {
        var records = await db.QaRecords.Where(q => q.ProjectId == projectId && !q.Answered &&
            q.ResolvedByKnowledgeId == null).ToListAsync();
        foreach (var record in records.Where(q => q.Question.Trim() == question))
            record.ResolvedByKnowledgeId = knowledgeId;
    }
}
