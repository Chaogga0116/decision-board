using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Application;

// 整理待補的問題，並將管理者補上的決定與問題一併保存、建立索引。
public class KnowledgeService(BoardDb db, Retrieval retrieval)
{
    public async Task<List<KnowledgeGapResponse>> GapsAsync(int projectId)
    {
        var records = await db.QaRecords.AsNoTracking()
            .Where(record => record.ProjectId == projectId && !record.Answered && record.ResolvedByKnowledgeId == null)
            .ToListAsync();
        return records
            .GroupBy(record => record.Question.Trim())
            .Select(group =>
            {
                var latest = group.OrderByDescending(record => record.CreatedAt)
                    .ThenByDescending(record => record.Id)
                    .First();
                return new KnowledgeGapResponse(latest.Id, group.Key, group.Count(), latest.CreatedAt);
            })
            .OrderByDescending(gap => gap.LastAskedAt)
            .ThenByDescending(gap => gap.Id)
            .Take(50)
            .ToList();
    }

    public async Task<KnowledgeEntryResponse> CreateAsync(int projectId, int userId, KnowledgeRequest request)
    {
        WorkflowRules.ValidateText(request.Title, 200, true);
        WorkflowRules.ValidateText(request.Body, 4000, true);
        // BR-17：手動決定之後也會送給 AI，疑似密碼不得保存。
        SecretScanner.EnsureSafe([request.Title, request.Body]);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var question = request.ResolvesQuestionId.HasValue
            ? await db.QaRecords.SingleOrDefaultAsync(record =>
                record.ProjectId == projectId && record.Id == request.ResolvesQuestionId)
                ?? throw new DomainException(ErrorCodes.NotFound, 404, "找不到問題")
            : null;
        var entry = new KnowledgeEntry
        {
            ProjectId = projectId, DecidedById = userId, Title = request.Title.Trim(), Body = request.Body.Trim(),
            // BR-18：問題原文跟著決定保存，補知識後即使用字不同也能找到。
            RelatedQuestion = question?.Question
        };
        db.KnowledgeEntries.Add(entry);
        await db.SaveChangesAsync();
        if (question is not null) await ResolveAsync(projectId, question.Question.Trim(), entry.Id);
        await retrieval.IndexAsync(entry);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        var name = await db.Users
            .Where(user => user.Id == userId)
            .Select(user => user.DisplayName)
            .SingleAsync();
        return KnowledgeEntryResponse.From(entry, name, null);
    }

    private async Task ResolveAsync(int projectId, string question, int knowledgeId)
    {
        // BR-18：同一句未答問題一起結案，避免重複提問仍留在待補清單。
        var records = await db.QaRecords
            .Where(record => record.ProjectId == projectId && !record.Answered && record.ResolvedByKnowledgeId == null)
            .ToListAsync();
        foreach (var record in records.Where(record => record.Question.Trim() == question))
            record.ResolvedByKnowledgeId = knowledgeId;
    }
}
