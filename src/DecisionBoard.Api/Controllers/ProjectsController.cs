using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using DecisionBoard.Api.Application;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Controllers;

public record CreateRequest([Required, EnumDataType(typeof(ItemKind))] ItemKind? Kind, [Required, MaxLength(200)] string Title, [MaxLength(8000)] string? Description, int? ParentId);
public record EditRequest([Required] int? Version, [Required, MaxLength(200)] string Title, [MaxLength(8000)] string? Description);
public record MoveRequest([Required] int? Version, [Required] int? ToStageId);
public record ApproveRequest([Required] int? Version, [Required] List<Resolution> Resolutions);
public record RejectRequest([Required] int? Version, [Required, MaxLength(500)] string Note);
public record AskRequest([Required, MaxLength(500)] string Question);
[Authorize, ApiController, Route("api/projects")]
public class ProjectsController(BoardDb db, ProjectAccess access, BoardService service, Retrieval retrieval, IAiProvider ai) : ControllerBase
{
    private int UserId => int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
    [HttpGet, EndpointSummary("列出我參與的專案與角色")]
    public async Task<object> Projects() => await (from m in db.ProjectMembers join p in db.Projects on m.ProjectId equals p.Id where m.UserId == UserId select new { p.Id, p.Name, m.Role }).ToListAsync();
    [HttpGet("{pid:int}/board"), EndpointSummary("取得專案看板、階段及可走路徑")]
    public async Task<object> Board(int pid)
    {
        await access.Require(pid, UserId);
        var stages = await db.Stages.Where(s => s.ProjectId == pid).OrderBy(s => s.Order).ToListAsync();
        var ids = stages.Select(s => s.Id).ToArray();
        return new { stages, transitions = await db.StageTransitions.Where(t => ids.Contains(t.FromStageId) && ids.Contains(t.ToStageId)).ToListAsync(), workItems = await db.WorkItems.Where(w => w.ProjectId == pid).OrderBy(w => w.Number).ToListAsync() };
    }
    [HttpPost("{pid:int}/work-items"), EndpointSummary("從起點建立卡片")]
    public async Task<object> Create(int pid, CreateRequest request)
    {
        await access.Require(pid, UserId, Role.Member);
        return await service.Create(pid, UserId, request.Kind!.Value, request.Title, request.Description, request.ParentId);
    }
    [HttpGet("{pid:int}/work-items/{id:int}"), EndpointSummary("取得卡片、建議與子工作")]
    public async Task<object> Detail(int pid, int id)
    {
        await access.Require(pid, UserId);
        var item = await service.Item(pid, id);
        var node = JsonSerializer.SerializeToNode(item, BoardService.Json)!;
        node["runs"] = JsonSerializer.SerializeToNode((await db.AiRuns.AsNoTracking().Where(r => r.ProjectId == pid && r.WorkItemId == id).OrderByDescending(r => r.Id).ToListAsync()).Select(RunView), BoardService.Json);
        node["children"] = JsonSerializer.SerializeToNode(await db.WorkItems.Where(w => w.ProjectId == pid && w.ParentId == id).ToListAsync(), BoardService.Json);
        return node;
    }
    [HttpPatch("{pid:int}/work-items/{id:int}"), EndpointSummary("修改卡片標題與描述")]
    public async Task<object> Edit(int pid, int id, EditRequest request)
    {
        await access.Require(pid, UserId, Role.Member);
        return await service.Edit(pid, id, request.Version!.Value, request.Title, request.Description);
    }
    [HttpPost("{pid:int}/work-items/{id:int}/move"), EndpointSummary("依允許的路徑移動卡片")]
    public async Task<object> Move(int pid, int id, MoveRequest request)
    {
        await access.Require(pid, UserId, Role.Member);
        return await service.Move(pid, id, request.Version!.Value, request.ToStageId!.Value);
    }
    [HttpPost("{pid:int}/work-items/{id:int}/runs"), EndpointSummary("重新執行失敗或退回的建議工作")]
    public async Task<object> Retry(int pid, int id)
    {
        await access.Require(pid, UserId, Role.Member);
        return RunView(await service.Retry(pid, id));
    }
    private static object RunView(AiRun run) => new
    {
        run.Id, run.ProjectId, run.WorkItemId, run.StageId, run.AgentId,
        run.ContentVersion, run.Status, run.ErrorCode, run.Provider, run.CreatedAt,
        run.DecidedById, run.DecidedAt, run.RejectionNote,
        proposal = run.ProposalJson is null ? null : JsonSerializer.Deserialize<Proposal>(run.ProposalJson, BoardService.Json)
    };
    [HttpGet("{pid:int}/runs/{runId:int}"), EndpointSummary("取得建議工作狀態與內容")]
    public async Task<object> Run(int pid, int runId)
    {
        await access.Require(pid, UserId);
        return RunView(await service.Run(pid, runId));
    }
    [HttpPost("{pid:int}/runs/{runId:int}/approve"), EndpointSummary("處理衝突並同意建議")]
    public async Task<object> Approve(int pid, int runId, ApproveRequest request)
    {
        await access.Require(pid, UserId, Role.Owner);
        return await service.Decide(pid, runId, UserId, request.Version!.Value, request.Resolutions, null, true);
    }
    [HttpPost("{pid:int}/runs/{runId:int}/reject"), EndpointSummary("填寫原因並退回建議")]
    public async Task<object> Reject(int pid, int runId, RejectRequest request)
    {
        await access.Require(pid, UserId, Role.Owner);
        return await service.Decide(pid, runId, UserId, request.Version!.Value, null, request.Note, false);
    }
    [HttpGet("{pid:int}/knowledge"), EndpointSummary("列出決定與取代關係")]
    public async Task<object> Knowledge(int pid)
    {
        await access.Require(pid, UserId);
        return await db.KnowledgeEntries.Where(k => k.ProjectId == pid).OrderByDescending(k => k.DecidedAt).ToListAsync();
    }
    [HttpPost("{pid:int}/ask"), EnableRateLimiting("ask"), EndpointSummary("依本專案決定回答並附出處")]
    public async Task<object> Ask(int pid, AskRequest request)
    {
        await access.Require(pid, UserId);
        BoardService.Text(request.Question, 500, true);
        var knowledge = await retrieval.Search(pid, TextGrams.Question(request.Question));
        var answer = Answer.NotFound();
        if (knowledge.Count > 0)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(HttpContext.RequestAborted);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            try { answer = AnswerValidator.Validate(await ai.AnswerAsync(new(request.Question, knowledge), timeout.Token).WaitAsync(timeout.Token), knowledge); }
            catch (OperationCanceledException) when (!HttpContext.RequestAborted.IsCancellationRequested) { throw new DomainException("ai_timeout", 502, "回答逾時"); }
            catch (DomainException) { throw; }
            catch (Exception) { throw new DomainException("ai_failed", 502, "暫時無法回答"); }
        }
        db.QaRecords.Add(new() { ProjectId = pid, UserId = UserId, Question = request.Question, Answered = answer.Answered, Answer = answer.AnswerText, CitationsJson = JsonSerializer.Serialize(answer.Citations, BoardService.Json) });
        await db.SaveChangesAsync();
        return new { answer.Answered, answer = answer.AnswerText, answer.Citations, provider = ai.Name };
    }
}
