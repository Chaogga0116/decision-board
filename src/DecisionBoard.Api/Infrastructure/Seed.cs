using System.Security.Cryptography;
using System.Text.Json;
using DecisionBoard.Api.Application;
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
        var reviewer = new Agent
        {
            ProjectId = projectId,
            Name = "驗收檢查員",
            Mode = AgentMode.Review,
            Instructions = "核對卡片做完的內容有沒有照目前有效的決定。只看決定有沒有被遵守，不評論寫法好壞。",
            Skills =
            [
                new Skill
                {
                    ProjectId = projectId,
                    Name = "逐條核對決定",
                    Instructions = "把決定拆成一條一條的要求，逐條對照這次做的內容。不符的地方引用決定原文。"
                }
            ]
        };
        db.Agents.AddRange(agent, reviewer);
        await db.SaveChangesAsync();
        // 兩種卡片用同一組欄位，需求拆成 task 之後仍在同一張板上。
        foreach (var kind in new[] { ItemKind.Story, ItemKind.Task })
            await CreateStagesAsync(db, projectId, agent.Id, reviewer.Id, kind);
    }

    private static async Task CreateStagesAsync(
        BoardDb db, int projectId, int plannerId, int reviewerId, ItemKind kind)
    {
        var labels = new[] { "Todo", "Doing", "AI Review", "E2E Review", "Done" };
        var stages = labels.Select((label, index) => new Stage
        {
            ProjectId = projectId,
            Kind = kind,
            Name = label,
            Order = index,
            IsInitial = index == 0,
            IsTerminal = index == labels.Length - 1,
            AgentId = index == 2 ? reviewerId : kind == ItemKind.Story && index == 1 ? plannerId : null,
            RequiresApproval = index == 2 || kind == ItemKind.Story && index == 1
        }).ToArray();
        db.Stages.AddRange(stages);
        await db.SaveChangesAsync();
        for (var index = 0; index < stages.Length - 1; index++)
        {
            db.StageTransitions.Add(new() { FromStageId = stages[index].Id, ToStageId = stages[index + 1].Id });
            if (!stages[index + 1].IsTerminal)
                db.StageTransitions.Add(new() { FromStageId = stages[index + 1].Id, ToStageId = stages[index].Id });
        }
        // 人工驗收沒過，直接退回去做，不必再經過一次核對階段。
        db.StageTransitions.Add(new() { FromStageId = stages[3].Id, ToStageId = stages[1].Id });
    }

    private static async Task CreateKnowledgeAndStoryAsync(BoardDb db)
    {
        var entries = CreateDecisions();
        db.KnowledgeEntries.AddRange(entries);
        await db.SaveChangesAsync();
        var stages = await db.Stages.Where(stage => stage.ProjectId == 1).ToListAsync();
        await CreateCardsAsync(db, stages, entries.Single(entry => entry.Title == "訂單取消期限"));
        var retrieval = new Retrieval(db);
        foreach (var entry in entries) await retrieval.IndexAsync(entry);
    }

    private static async Task CreateCardsAsync(BoardDb db, List<Stage> stages, KnowledgeEntry decision)
    {
        var number = 0;
        WorkItem Add(ItemKind kind, int stage, string title, string description, int? parentId = null, int? assignee = null)
        {
            var item = new WorkItem
            {
                ProjectId = 1, Number = ++number, Kind = kind, ParentId = parentId, Title = title,
                Description = description, AssigneeId = assignee, CreatedById = 1,
                StageId = stages.Single(saved => saved.Kind == kind && saved.Order == stage).Id
            };
            db.WorkItems.Add(item);
            return item;
        }
        Add(ItemKind.Story, 0, "報表改成每天自動寄送",
            "客戶希望不用再手動匯出報表，改成每天自動寄送。\n- 每天早上 8 點自動寄送報表\n- 寄送失敗時通知管理者", assignee: 1);
        Add(ItemKind.Story, 0, "新增訂單前要先有草稿",
            "客戶希望新增訂單時可以先存成草稿，確認後再正式儲存。\n" +
            "- 新增「存成草稿」按鈕\n- 草稿清單可以繼續編輯\n- 正式送出後移除草稿", assignee: 1);
        var story = Add(ItemKind.Story, 1, "客人可以自己取消訂單",
            "客人常打電話來取消訂單，希望可以自己在網站上取消。", assignee: 1);
        await db.SaveChangesAsync();
        Add(ItemKind.Task, 4, "訂單頁加上取消按鈕", "", story.Id, 2);
        Add(ItemKind.Task, 3, "超過期限時按鈕改成說明文字", "出貨前一天 18:00 之後不能取消，顯示客服時間。", story.Id, 2);
        Add(ItemKind.Task, 1, "取消後通知冷藏車排班", "當天 18:00 前整理一次取消名單給排班的人。", story.Id, 2);
        Add(ItemKind.Task, 0, "取消訂單時可以填原因", "選填，之後統計用。", story.Id);
        Add(ItemKind.Task, 1, "付款頁加上信用卡", "客人反映轉帳麻煩，付款時可以選信用卡。", assignee: 2);
        // 範例需求已經走過「同意」，所以有對應的決定與紀錄。
        decision.SourceWorkItemId = story.Id;
        db.AiRuns.Add(new()
        {
            ProjectId = 1, WorkItemId = story.Id, StageId = story.StageId, ContentVersion = 1,
            AgentId = stages.Single(stage => stage.Id == story.StageId).AgentId!.Value,
            Status = RunStatus.Approved, DecidedById = 1, CreatedAt = decision.DecidedAt, DecidedAt = decision.DecidedAt,
            ProposalJson = JsonSerializer.Serialize(new Proposal("客人可以在期限前自己取消訂單。",
                new(decision.Title, decision.Body), [], [], []), ApiJson.Json)
        });
        await db.SaveChangesAsync();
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
