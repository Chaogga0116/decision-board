using DecisionBoard.Api.Domain;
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
    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<User>().HasIndex(x => x.UserName).IsUnique();
        m.Entity<ProjectMember>().HasKey(x => new { x.ProjectId, x.UserId });
        m.Entity<ProjectMember>().Property(x => x.Role).HasConversion<string>();
        m.Entity<StageTransition>().HasKey(x => new { x.FromStageId, x.ToStageId });
        m.Entity<Stage>().Property(x => x.Kind).HasConversion<string>();
        m.Entity<WorkItem>().Property(x => x.Kind).HasConversion<string>();
        m.Entity<WorkItem>().Property(x => x.Version).IsConcurrencyToken();
        m.Entity<WorkItem>().HasIndex(x => new { x.ProjectId, x.Number }).IsUnique();
        m.Entity<AiRun>().Property(x => x.Status).HasConversion<string>();
        m.Entity<AiRun>().HasIndex(x => x.WorkItemId).IsUnique().HasFilter("Status IN ('Queued', 'Running', 'AwaitingApproval')");
        m.Entity<Agent>().HasMany(x => x.Skills).WithMany(x => x.Agents);
        var utc = new ValueConverter<DateTime, DateTime>(v => v.ToUniversalTime(), v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
        foreach (var property in m.Model.GetEntityTypes().SelectMany(e => e.GetProperties()).Where(p => p.ClrType == typeof(DateTime) || p.ClrType == typeof(DateTime?)))
            property.SetValueConverter(utc);
    }
}
