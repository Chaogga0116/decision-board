using DecisionBoard.Api.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DecisionBoard.Api.Infrastructure;

public class BoardDb(DbContextOptions<BoardDb> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<Project> Projects => Set<Project>();

    public DbSet<ProjectMember> ProjectMembers => Set<ProjectMember>();

    public DbSet<Stage> Stages => Set<Stage>();

    public DbSet<StageTransition> StageTransitions => Set<StageTransition>();

    public DbSet<Agent> Agents => Set<Agent>();

    public DbSet<Skill> Skills => Set<Skill>();

    public DbSet<WorkItem> WorkItems => Set<WorkItem>();

    public DbSet<AiRun> AiRuns => Set<AiRun>();

    public DbSet<KnowledgeEntry> KnowledgeEntries => Set<KnowledgeEntry>();

    public DbSet<QaRecord> QaRecords => Set<QaRecord>();

    public DbSet<AiCredential> AiCredentials => Set<AiCredential>();

    // 一個回應由好幾個查詢拼成時使用：全部讀同一個時間點的資料，期間別人照常寫入（WAL）。
    public async Task<T> SnapshotAsync<T>(Func<Task<T>> read)
    {
        await Database.OpenConnectionAsync();
        try
        {
            var connection = (SqliteConnection)Database.GetDbConnection();
            await using var snapshot = connection.BeginTransaction(deferred: true);
            await using var scope = await Database.UseTransactionAsync(snapshot);
            return await read();
        }
        finally
        {
            await Database.CloseConnectionAsync();
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AiCredential>().HasKey(credential => credential.ProjectId);
        modelBuilder.Entity<User>().HasIndex(user => user.UserName).IsUnique();
        modelBuilder.Entity<Project>().Property(project => project.WorkflowVersion).IsConcurrencyToken();
        modelBuilder.Entity<ProjectMember>().HasKey(member => new { member.ProjectId, member.UserId });
        modelBuilder.Entity<ProjectMember>().Property(member => member.Role).HasConversion<string>();
        modelBuilder.Entity<StageTransition>().HasKey(transition => new
        {
            transition.FromStageId, transition.ToStageId
        });
        modelBuilder.Entity<Stage>().Property(stage => stage.Kind).HasConversion<string>();
        modelBuilder.Entity<WorkItem>().Property(item => item.Kind).HasConversion<string>();
        modelBuilder.Entity<WorkItem>().Property(item => item.Version).IsConcurrencyToken();
        modelBuilder.Entity<WorkItem>().HasIndex(item => new { item.ProjectId, item.Number }).IsUnique();
        modelBuilder.Entity<AiRun>().Property(run => run.Status).HasConversion<string>();
        modelBuilder.Entity<Agent>().Property(agent => agent.Mode).HasConversion<string>();
        modelBuilder.Entity<AiRun>().HasIndex(run => run.WorkItemId)
            .IsUnique().HasFilter("Status IN ('Queued', 'Running', 'AwaitingApproval')");
        modelBuilder.Entity<Agent>().HasMany(agent => agent.Skills).WithMany(skill => skill.Agents);
        ConfigureUtcDates(modelBuilder);
    }

    private static void ConfigureUtcDates(ModelBuilder modelBuilder)
    {
        var utc = new ValueConverter<DateTime, DateTime>(value => value.ToUniversalTime(),
            value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
        var dateProperties = modelBuilder.Model.GetEntityTypes()
            .SelectMany(entity => entity.GetProperties())
            .Where(property => property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTime?));
        foreach (var property in dateProperties)
            property.SetValueConverter(utc);
    }
}
