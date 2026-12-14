using System.Text.Json;
using System.Text.Json.Serialization;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Application;

public record Resolution(int KnowledgeId, string Action);
public class BoardService(BoardDb db, Retrieval retrieval, RunQueue queue)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };
    private static DomainException Error(string code, object? extra = null) => new(code, code == "conflict_unresolved" ? 422 : 409,
        code switch
        {
            "version_conflict" => "卡片已被修改，請重新讀取",
            "stale_proposal" => "建議已過期",
            "already_decided" => "這項建議已經決定",
            "conflict_unresolved" => "請逐項處理衝突",
            _ => "目前無法執行這項操作"
        }, extra);
    public async Task<WorkItem> Item(int pid, int id) => await db.WorkItems.SingleOrDefaultAsync(w => w.ProjectId == pid && w.Id == id) ?? throw new DomainException("not_found", 404, "找不到卡片");
    public async Task<AiRun> Run(int pid, int id) => await db.AiRuns.AsNoTracking().SingleOrDefaultAsync(r => r.ProjectId == pid && r.Id == id) ?? throw new DomainException("not_found", 404, "找不到工作");
    public static void CheckVersion(WorkItem item, int version)
    {
        if (item.Version != version) throw Error("version_conflict");
    }
    public static void Text(string? value, int max, bool required = false)
    {
        if ((required && string.IsNullOrWhiteSpace(value)) || (value?.Length ?? 0) > max)
            throw new DomainException("validation_failed", 400, "欄位未填或超過長度上限");
    }
    private async Task<int> Number(int pid) => (await db.WorkItems.Where(w => w.ProjectId == pid).Select(w => (int?)w.Number).MaxAsync() ?? 0) + 1;
    public async Task<WorkItem> Create(int pid, int uid, ItemKind kind, string title, string? description, int? parentId)
    {
        Text(title, 200, true);
        Text(description, 8000);
        await using var tx = await db.Database.BeginTransactionAsync();
        if (parentId.HasValue && (kind != ItemKind.Task || (await Item(pid, parentId.Value)).Kind != ItemKind.Story))
            throw new DomainException("validation_failed", 400, "父卡片必須是同專案的故事");
        var item = new WorkItem
        {
            ProjectId = pid, Number = await Number(pid), Kind = kind, ParentId = parentId,
            Title = title.Trim(), Description = description?.Trim() ?? "", CreatedById = uid,
            StageId = await db.Stages.Where(s => s.ProjectId == pid && s.Kind == kind && s.IsInitial).Select(s => s.Id).SingleAsync()
        };
        db.WorkItems.Add(item);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return item;
    }
    private Task Stale(int id) => db.AiRuns.Where(r => r.WorkItemId == id && (r.Status == RunStatus.Queued || r.Status == RunStatus.Running || r.Status == RunStatus.AwaitingApproval))
        .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, RunStatus.Stale));
    public async Task<WorkItem> Edit(int pid, int id, int version, string title, string? description)
    {
        Text(title, 200, true);
        Text(description, 8000);
        await using var tx = await db.Database.BeginTransactionAsync();
        var item = await Item(pid, id);
        CheckVersion(item, version);
        var body = description?.Trim() ?? "";
        if (item.Title != title.Trim() || item.Description != body)
        {
            item.ContentVersion++;
            await Stale(id);
        }
        item.Title = title.Trim();
        item.Description = body;
        item.Version++;
        item.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return item;
    }
    private async Task<AiRun> Enqueue(WorkItem item, Stage stage)
    {
        if (await db.AiRuns.CountAsync(r => r.ProjectId == item.ProjectId && r.WorkItemId == item.Id && r.StageId == stage.Id && r.ContentVersion == item.ContentVersion) >= 3)
            throw Error("run_limit_reached");
        var run = new AiRun
        {
            ProjectId = item.ProjectId, WorkItemId = item.Id, StageId = stage.Id,
            AgentId = stage.AgentId!.Value, ContentVersion = item.ContentVersion
        };
        db.AiRuns.Add(run);
        return run;
    }
    public async Task<WorkItem> Move(int pid, int id, int version, int targetId)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var item = await Item(pid, id);
        CheckVersion(item, version);
        var stage = await db.Stages.SingleAsync(s => s.ProjectId == pid && s.Id == item.StageId);
        var allowed = await db.StageTransitions.Where(t => t.FromStageId == stage.Id).Select(t => t.ToStageId).ToArrayAsync();
        var target = await db.Stages.SingleOrDefaultAsync(s => s.ProjectId == pid && s.Id == targetId);
        if (target is null) throw new DomainException("not_found", 404, "找不到階段");
        if (target.Kind != item.Kind || !allowed.Contains(target.Id)) throw Error("transition_not_allowed", new { allowedStages = allowed });
        if (stage.RequiresApproval && target.Order > stage.Order && !await db.AiRuns.AnyAsync(r => r.ProjectId == pid && r.WorkItemId == id && r.StageId == stage.Id && r.ContentVersion == item.ContentVersion && r.Status == RunStatus.Approved))
            throw Error("approval_required");
        if (item.Kind == ItemKind.Story && target.IsTerminal && await db.WorkItems.AnyAsync(w => w.ProjectId == pid && w.ParentId == id && !db.Stages.Any(s => s.ProjectId == pid && s.Id == w.StageId && s.IsTerminal)))
            throw Error("children_not_done");
        await Stale(id);
        item.StageId = target.Id;
        item.Version++;
        item.UpdatedAt = DateTime.UtcNow;
        var run = target.AgentId.HasValue ? await Enqueue(item, target) : null;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        if (run is not null) queue.Notify(run.Id);
        return item;
    }
    public async Task<AiRun> Retry(int pid, int id)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var item = await Item(pid, id);
        var stage = await db.Stages.SingleAsync(s => s.ProjectId == pid && s.Id == item.StageId);
        var runs = await db.AiRuns.Where(r => r.ProjectId == pid && r.WorkItemId == id).OrderByDescending(r => r.Id).ToListAsync();
        if (!stage.AgentId.HasValue || runs.Count == 0 || runs[0].Status is not (RunStatus.Failed or RunStatus.Rejected or RunStatus.Stale)) throw Error("run_not_retryable");
        var run = await Enqueue(item, stage);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        queue.Notify(run.Id);
        return run;
    }
    public async Task<WorkItem> Decide(int pid, int runId, int uid, int version, List<Resolution>? resolutions, string? note, bool approve)
    {
        if (!approve) Text(note, 500, true);
        await using var tx = await db.Database.BeginTransactionAsync();
        var count = await db.AiRuns.Where(r => r.ProjectId == pid && r.Id == runId && r.Status == RunStatus.AwaitingApproval)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, approve ? RunStatus.Approved : RunStatus.Rejected).SetProperty(r => r.DecidedById, uid).SetProperty(r => r.DecidedAt, DateTime.UtcNow).SetProperty(r => r.RejectionNote, note));
        var run = await Run(pid, runId);
        if (count == 0) throw Error(run.Status == RunStatus.Stale ? "stale_proposal" : "already_decided");
        var item = await Item(pid, run.WorkItemId);
        if (item.StageId != run.StageId || item.ContentVersion != run.ContentVersion) throw Error("stale_proposal");
        CheckVersion(item, version);
        if (approve)
        {
            var proposal = JsonSerializer.Deserialize<Proposal>(run.ProposalJson!, Json)!;
            var conflicts = proposal.Conflicts.Select(c => c.KnowledgeId).ToArray();
            var missing = conflicts.Where(id => resolutions?.Count(r => r is not null && r.KnowledgeId == id && r.Action is "supersede" or "keep") != 1).ToArray();
            if (missing.Length > 0 || resolutions is null || resolutions.Count != conflicts.Length || resolutions.Any(r => r is null || !conflicts.Contains(r.KnowledgeId)))
                throw Error("conflict_unresolved", new { missing });
            var entry = new KnowledgeEntry
            {
                ProjectId = pid, Title = proposal.Decision.Title, Body = proposal.Decision.Body,
                SourceWorkItemId = item.Id, DecidedById = uid
            };
            db.KnowledgeEntries.Add(entry);
            await db.SaveChangesAsync();
            foreach (var resolution in resolutions.Where(r => r.Action == "supersede"))
                if (await db.KnowledgeEntries.Where(k => k.ProjectId == pid && k.Id == resolution.KnowledgeId && k.SupersededById == null).ExecuteUpdateAsync(s => s.SetProperty(k => k.SupersededById, entry.Id)) != 1)
                    throw Error("stale_proposal");
            var agent = await db.Agents.SingleAsync(a => a.ProjectId == pid && a.Id == run.AgentId);
            if (agent.AllowCreateTasks && proposal.Tasks.Count > 0)
            {
                var start = await db.Stages.SingleAsync(s => s.ProjectId == pid && s.Kind == ItemKind.Task && s.IsInitial);
                var number = await Number(pid);
                foreach (var task in proposal.Tasks) db.WorkItems.Add(new()
                {
                    ProjectId = pid, Number = number++, Kind = ItemKind.Task, ParentId = item.Id,
                    StageId = start.Id, Title = task.Title, Description = task.Description, CreatedById = uid
                });
            }
            await retrieval.Index(entry);
        }
        item.Version++;
        item.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return item;
    }
}
