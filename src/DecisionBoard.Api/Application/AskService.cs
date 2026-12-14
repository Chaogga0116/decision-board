using System.Text.Json;
using DecisionBoard.Api.Controllers.Contracts;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DecisionBoard.Api.Application;

// 只依本專案檢索結果回答，驗證 AI 出處並保存問答紀錄。
public class AskService(BoardDb db, Retrieval retrieval, AiProviderResolver resolver, IOptions<AiOptions> options)
{
    public async Task<AskResponse> AskAsync(
        int projectId, int userId, string question, CancellationToken cancellationToken)
    {
        WorkflowRules.ValidateText(question, 500, true);
        SecretScanner.EnsureSafe([question]);
        var knowledge = await retrieval.SearchAsync(projectId, TextGrams.Question(question));
        SecretScanner.EnsureSafe(knowledge
            .SelectMany(entry => new[] { entry.Title, entry.Body, entry.RelatedQuestion }));
        var ai = await resolver.ResolveAsync(projectId);
        var answer = knowledge.Count == 0
            ? Answer.NotFound()
            : await GenerateAnswerAsync(ai, question, knowledge, cancellationToken);
        db.QaRecords.Add(new()
        {
            ProjectId = projectId,
            UserId = userId,
            Question = question,
            Answered = answer.Answered,
            Answer = answer.AnswerText,
            CitationsJson = JsonSerializer.Serialize(answer.Citations, ApiJson.Json)
        });
        await db.SaveChangesAsync();
        var citations = await BuildCitationsAsync(projectId, answer, knowledge);
        return new(answer.Answered, answer.AnswerText, citations, ai.Name, ai.Model);
    }

    private async Task<Answer> GenerateAnswerAsync(
        IAiProvider ai, string question, List<KnowledgeEntry> knowledge, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.TimeoutSeconds));
        try
        {
            var answer = await ai.AnswerAsync(new(question, knowledge), timeout.Token).WaitAsync(timeout.Token);
            return AnswerValidator.Validate(answer, knowledge);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new DomainException(ErrorCodes.AiTimeout, 502, "回答逾時");
        }
        catch (DomainException)
        {
            throw;
        }
        catch (Exception)
        {
            throw new DomainException(ErrorCodes.AiFailed, 502, "暫時無法回答");
        }
    }

    private async Task<List<CitationResponse>> BuildCitationsAsync(
        int projectId, Answer answer, List<KnowledgeEntry> knowledge)
    {
        var citations = new List<CitationResponse>();
        foreach (var citation in answer.Citations)
        {
            var entry = knowledge.Single(entry => entry.Id == citation.KnowledgeId);
            var displayName = await db.Users
                .Where(user => user.Id == entry.DecidedById)
                .Select(user => user.DisplayName)
                .SingleAsync();
            var sourceNumber = await db.WorkItems
                .Where(item => item.ProjectId == projectId && item.Id == entry.SourceWorkItemId)
                .Select(item => (int?)item.Number)
                .SingleOrDefaultAsync();
            citations.Add(new(entry.Id, entry.Title, citation.Quote, entry.DecidedAt,
                displayName, sourceNumber, entry.SupersededById is null));
        }
        return citations;
    }

    public Task<List<KnowledgeEntryResponse>> KnowledgeAsync(int projectId)
    {
        var query =
            from entry in db.KnowledgeEntries
            join user in db.Users on entry.DecidedById equals user.Id
            join item in db.WorkItems on entry.SourceWorkItemId equals item.Id into items
            from item in items.DefaultIfEmpty()
            where entry.ProjectId == projectId
            orderby entry.DecidedAt descending
            select new KnowledgeEntryResponse(entry.Id, entry.ProjectId, entry.Title, entry.Body,
                entry.SourceWorkItemId, entry.DecidedById, entry.DecidedAt, entry.SupersededById,
                user.DisplayName, item == null ? null : item.Number, entry.RelatedQuestion);
        return query.ToListAsync();
    }
}
