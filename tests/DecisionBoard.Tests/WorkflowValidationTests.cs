using System.Net.Http.Json;
using System.Text.Json.Nodes;
using DecisionBoard.Api.Domain;
using DecisionBoard.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static DecisionBoard.Tests.TestSupport;
using static DecisionBoard.Tests.ManagementApiTests;

namespace DecisionBoard.Tests;

public class WorkflowValidationTests
{
    [Theory]
    [InlineData("空白代號", "代號不得空白或重複")]
    [InlineData("重複編號", "編號不可重複使用")]
    [InlineData("未知種類", "卡片種類必須")]
    [InlineData("未知路徑", "階段代號必須存在")]
    public void BR13_MalformedIdentitiesAndPathsRejected(string rule, string expected)
    {
        var stages = Stages();
        var paths = Paths();
        var existing = new[] { new Stage { Id = 1, Kind = ItemKind.Story } };
        switch (rule)
        {
            case "空白代號": stages[0] = stages[0] with { Key = " " }; break;
            case "重複編號":
                stages[0] = stages[0] with { Id = 1 };
                stages[1] = stages[1] with { Id = 1 };
                break;
            case "未知種類": stages[0] = stages[0] with { Kind = (ItemKind)99 }; break;
            case "未知路徑": paths.Add(new("Story0", "missing")); break;
        }
        Assert.Contains(WorkflowValidator.Validate(stages, paths, existing, new HashSet<int> { 1 }),
            reason => reason.Contains(expected, StringComparison.Ordinal));
    }
    private static List<WorkflowStage> Stages() => Enum.GetValues<ItemKind>().SelectMany(kind => new[]
    {
        new WorkflowStage(kind + "0", null, kind, "待辦", 0, true, false, null, false),
        new WorkflowStage(kind + "1", null, kind, "分析", 1, false, false, 1, true),
        new WorkflowStage(kind + "2", null, kind, "完成", 2, false, true, null, false)
    }).ToList();

    private static List<WorkflowTransition> Paths() => Enum.GetValues<ItemKind>().SelectMany(kind => new[]
    {
        new WorkflowTransition(kind + "0", kind + "1"), new WorkflowTransition(kind + "1", kind + "2")
    }).ToList();

    public static IEnumerable<object[]> Violations() =>
        from kind in Enum.GetValues<ItemKind>()
        from rule in new[] { "沒有起點", "兩個起點", "沒有終點", "起終相同", "名稱重複", "名稱空白", "名稱過長",
            "階段過多", "跨種類", "連自己", "到不了階段", "到不了終點", "終點綁定", "同意無綁定", "外部代理",
            "外部階段", "變更種類", "重複代號" }
        select new object[] { kind, rule };

    [Theory]
    [MemberData(nameof(Violations))]
    public void BR13_EveryConditionRejectedForBothKinds(ItemKind kind, string rule)
    {
        var stages = Stages();
        var paths = Paths();
        var offset = kind == ItemKind.Story ? 0 : 3;
        var start = stages[offset];
        var middle = stages[offset + 1];
        var end = stages[offset + 2];
        var existing = new List<Stage> { new() { Id = 1, Kind = kind } };
        var expected = rule switch
        {
            "沒有起點" or "兩個起點" => "剛好有一個起點",
            "沒有終點" => "至少要有一個終點",
            "起終相同" => "起點與終點必須不同",
            "名稱重複" => "名稱不可重複",
            "名稱空白" or "名稱過長" => "1～30 字",
            "階段過多" => "最多 12",
            "跨種類" => "只能連同一種",
            "連自己" => "不能連自己",
            "到不了階段" => "每個階段都必須能從起點走到",
            "到不了終點" => "起點必須能走到某個終點",
            "終點綁定" => "不能綁 Agent",
            "同意無綁定" => "必須綁 Agent",
            "外部代理" => "Agent 必須屬於本專案",
            "外部階段" or "變更種類" => "編號不屬於本專案或變更了卡片種類",
            _ => "代號不得空白或重複"
        };
        switch (rule)
        {
            case "沒有起點": stages[offset] = start with { IsInitial = false }; break;
            case "兩個起點": stages[offset + 1] = middle with { IsInitial = true }; break;
            case "沒有終點": stages[offset + 2] = end with { IsTerminal = false }; break;
            case "起終相同": stages[offset] = start with { IsTerminal = true }; break;
            case "名稱重複": stages[offset + 1] = middle with { Name = start.Name }; break;
            case "名稱空白": stages[offset + 1] = middle with { Name = " " }; break;
            case "名稱過長": stages[offset + 1] = middle with { Name = new string('字', 31) }; break;
            case "階段過多":
                for (var i = 3; i < 13; i++)
                {
                    stages.Add(middle with { Key = kind + i.ToString(), Name = "階段" + i });
                    paths.Add(new(start.Key, kind + i.ToString()));
                }
                break;
            case "跨種類": paths.Add(new(start.Key, (kind == ItemKind.Story ? "Task" : "Story") + "0")); break;
            case "連自己": paths.Add(new(middle.Key, middle.Key)); break;
            case "到不了階段": paths.RemoveAll(p => p.ToKey == middle.Key); break;
            case "到不了終點": paths.RemoveAll(p => p.ToKey == end.Key); break;
            case "終點綁定": stages[offset + 2] = end with { AgentId = 1 }; break;
            case "同意無綁定": stages[offset + 1] = middle with { AgentId = null }; break;
            case "外部代理": stages[offset + 1] = middle with { AgentId = 99 }; break;
            case "外部階段": stages[offset + 1] = middle with { Id = 99 }; break;
            case "變更種類":
                stages[offset + 1] = middle with { Id = 1 };
                existing[0].Kind = kind == ItemKind.Story ? ItemKind.Task : ItemKind.Story;
                break;
            case "重複代號": stages[offset + 1] = middle with { Key = start.Key }; break;
        }
        var reasons = WorkflowValidator.Validate(stages, paths, existing, new HashSet<int> { 1 });
        Assert.Contains(reasons, reason => reason.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void BR13_ValidAndMultipleReasonsAndCycle()
    {
        var stages = Stages();
        var paths = Paths();
        paths.Add(new("Story1", "Story0"));
        Assert.Empty(WorkflowValidator.Validate(stages, paths, [], new HashSet<int> { 1 }));
        stages[0] = stages[0] with { IsInitial = false, Name = "" };
        stages[2] = stages[2] with { AgentId = 99 };
        var reasons = WorkflowValidator.Validate(stages, paths, [], new HashSet<int> { 1 });
        Assert.Contains(reasons, r => r.Contains("1～30 字", StringComparison.Ordinal));
        Assert.Contains(reasons, r => r.Contains("不能綁 Agent", StringComparison.Ordinal));
        Assert.Contains(reasons, r => r.Contains("Agent 必須屬於本專案", StringComparison.Ordinal));
        Assert.Contains(reasons, r => r.Contains("剛好有一個起點", StringComparison.Ordinal));
    }

    [Fact]
    public async Task BR13_ApiReturnsAllReasonsAndNoChanges()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var before = await Workflow(client);
        var invalid = before.DeepClone();
        invalid["stages"]![0]!["name"] = new string('字', 31);
        invalid["stages"]![0]!["isTerminal"] = true;
        var response = await client.PutAsJsonAsync(Root + "workflow", invalid);
        await Error(response, 422, "workflow_invalid");
        Assert.True(JsonNode.Parse(await response.Content.ReadAsStringAsync())!["reasons"]!.AsArray().Count >= 2);
        Assert.Equal(before.ToJsonString(), (await Workflow(client)).ToJsonString());
    }

    [Fact]
    public async Task BR13_StorageFailureRollsBackVersionStagesAndPaths()
    {
        using var app = new TestApp();
        using var client = await app.Login();
        var before = await Workflow(client);
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoardDb>();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_paths BEFORE INSERT ON StageTransitions
            BEGIN SELECT RAISE(ABORT, 'test_failure'); END
            """);
        var updated = before.DeepClone();
        updated["stages"]![1]!["name"] = "改過的名稱";
        await Error(await client.PutAsJsonAsync(Root + "workflow", updated), 500, "internal_error");
        Assert.Equal(before.ToJsonString(), (await Workflow(client)).ToJsonString());
    }
}
