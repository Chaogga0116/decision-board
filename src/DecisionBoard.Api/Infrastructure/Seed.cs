using System.Security.Cryptography;
using DecisionBoard.Api.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace DecisionBoard.Api.Infrastructure;

public static class Seed
{
    public static async Task InitializeAsync(BoardDb db, IConfiguration config)
    {
        await db.Database.EnsureCreatedAsync();
        await db.Database.ExecuteSqlRawAsync(
            "CREATE VIRTUAL TABLE IF NOT EXISTS knowledge_fts USING fts5(project_id UNINDEXED, grams)");
        if (await db.Users.AnyAsync()) return;
        var password = config["Demo:Password"];
        var generated = string.IsNullOrWhiteSpace(password);
        if (generated) password = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        await using var transaction = await db.Database.BeginTransactionAsync();
        await CreateUsersAndProjectsAsync(db, password!);
        foreach (var projectId in new[] { 1, 2 }) await CreateProjectFlowAsync(db, projectId);
        await CreateKnowledgeAndStoryAsync(db);
        await transaction.CommitAsync();
        if (generated) Console.WriteLine($"示範帳號共用密碼（僅顯示一次）：{password}");
    }

    private static async Task CreateUsersAndProjectsAsync(BoardDb db, string password)
    {
        var names = new[] { ("an", "小安"), ("zhe", "阿哲"), ("mei", "美玲"), ("ming", "志明") };
        var hasher = new PasswordHasher<User>();
        foreach (var (name, display) in names)
        {
            var user = new User { UserName = name, DisplayName = display };
            user.PasswordHash = hasher.HashPassword(user, password);
            db.Users.Add(user);
        }
        db.Projects.AddRange(new Project { Name = "農場直送訂單系統" }, new Project { Name = "內部請假系統" });
        await db.SaveChangesAsync();
        db.ProjectMembers.AddRange(
            new ProjectMember { ProjectId = 1, UserId = 1, Role = Role.Owner },
            new ProjectMember { ProjectId = 1, UserId = 2, Role = Role.Member },
            new ProjectMember { ProjectId = 1, UserId = 3, Role = Role.Viewer },
            new ProjectMember { ProjectId = 2, UserId = 4, Role = Role.Owner });
    }

    private static async Task CreateProjectFlowAsync(BoardDb db, int projectId)
    {
        var agent = new Agent
        {
            ProjectId = projectId,
            Name = "需求分析師",
            AllowCreateTasks = true,
            Instructions = "根據卡片內容整理需求並提出決定建議。查閱既有決定，遇到衝突時交由管理者判斷。",
            Skills =
            [
                new Skill
                {
                    ProjectId = projectId,
                    Name = "拆解工作項目",
                    Instructions = "把需求拆成可驗收的工作項目。每個項目只描述一個清楚的成果。"
                },
                new Skill
                {
                    ProjectId = projectId,
                    Name = "比對既有決定",
                    Instructions = "比對需求與已有決定。引用原文指出限制，不代替管理者裁決。"
                }
            ]
        };
        db.Agents.Add(agent);
        await db.SaveChangesAsync();
        foreach (var kind in new[] { ItemKind.Story, ItemKind.Task })
            await CreateStagesAsync(db, projectId, agent.Id, kind);
    }

    private static async Task CreateStagesAsync(BoardDb db, int projectId, int agentId, ItemKind kind)
    {
        var labels = kind == ItemKind.Story
            ? new[] { "待辦", "需求分析", "進行中", "驗收", "完成" }
            : new[] { "待辦", "進行中", "完成" };
        var stages = labels.Select((label, index) => new Stage
        {
            ProjectId = projectId,
            Kind = kind,
            Name = label,
            Order = index,
            IsInitial = index == 0,
            IsTerminal = index == labels.Length - 1,
            AgentId = kind == ItemKind.Story && index == 1 ? agentId : null,
            RequiresApproval = kind == ItemKind.Story && index == 1
        }).ToArray();
        db.Stages.AddRange(stages);
        await db.SaveChangesAsync();
        for (var index = 0; index < stages.Length - 1; index++)
        {
            db.StageTransitions.Add(new() { FromStageId = stages[index].Id, ToStageId = stages[index + 1].Id });
            if (!stages[index + 1].IsTerminal)
                db.StageTransitions.Add(new() { FromStageId = stages[index + 1].Id, ToStageId = stages[index].Id });
        }
    }

    private static async Task CreateKnowledgeAndStoryAsync(BoardDb db)
    {
        var entries = CreateDecisions();
        db.KnowledgeEntries.AddRange(entries);
        var initialStageId = await db.Stages
            .Where(stage => stage.ProjectId == 1 && stage.Kind == ItemKind.Story && stage.IsInitial)
            .Select(stage => stage.Id)
            .SingleAsync();
        CreateStories(db, initialStageId);
        await db.SaveChangesAsync();
        var retrieval = new Retrieval(db);
        foreach (var entry in entries) await retrieval.IndexAsync(entry);
    }

    private static void CreateStories(BoardDb db, int initialStageId)
    {
        db.WorkItems.Add(new()
        {
            ProjectId = 1,
            Number = 1,
            Kind = ItemKind.Story,
            Title = "報表改成每天自動寄送",
            Description = "客戶希望不用再手動匯出報表，改成每天自動寄送。\n- 每天早上 8 點自動寄送報表\n- 寄送失敗時通知管理者",
            StageId = initialStageId,
            CreatedById = 1
        });
        db.WorkItems.Add(new()
        {
            ProjectId = 1,
            Number = 2,
            Kind = ItemKind.Story,
            Title = "新增訂單前要先有草稿",
            Description = "客戶希望新增訂單時可以先存成草稿，確認後再正式儲存。\n" +
                "- 新增「存成草稿」按鈕\n- 草稿清單可以繼續編輯\n- 正式送出後移除草稿",
            StageId = initialStageId,
            CreatedById = 1
        });
    }

    private static KnowledgeEntry[] CreateDecisions() =>
    [
        new()
        {
            ProjectId = 1, Title = "報表只做手動匯出", DecidedById = 1,
            Body = "報表只做手動匯出，不做每日自動寄送。理由：格式還沒定案，先避免寄錯。",
            DecidedAt = new(2026, 12, 3, 0, 0, 0, DateTimeKind.Utc)
        },
        new()
        {
            ProjectId = 1, Title = "付款只支援銀行轉帳", DecidedById = 1,
            Body = "付款僅支援銀行轉帳，暫不接信用卡。理由：每月訂單不到 100 筆，手續費不划算。",
            DecidedAt = new(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc)
        },
        new()
        {
            ProjectId = 1, Title = "訂單取消期限", DecidedById = 1,
            Body = "訂單在出貨前一天 18:00 前可以取消。理由：冷藏車在前一晚排班。",
            DecidedAt = new(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc)
        },
        new()
        {
            ProjectId = 1, Title = "新增訂單只需要儲存", DecidedById = 1,
            Body = "新增訂單只需要儲存，不做草稿。理由：第一版先讓流程跑起來。",
            DecidedAt = new(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc)
        },
        new()
        {
            ProjectId = 2, Title = "請假須提前三天", DecidedById = 4,
            Body = "特休須提前三天申請，病假不在此限。理由：方便安排代班。"
        }
    ];
}
