using Microsoft.EntityFrameworkCore;
using ScriptDeepView.Storage.Entities;

namespace ScriptDeepView.Storage;

/// <summary>Base SQLite des scans.</summary>
public sealed class ScriptDeepViewDbContext(DbContextOptions<ScriptDeepViewDbContext> options) : DbContext(options)
{
    public DbSet<ScanEntity> Scans => Set<ScanEntity>();

    public DbSet<ScriptFileEntity> ScriptFiles => Set<ScriptFileEntity>();

    public DbSet<FindingEntity> Findings => Set<FindingEntity>();

    public DbSet<AiAnalysisEntity> AiAnalyses => Set<AiAnalysisEntity>();

    public DbSet<LanguageCorrectionEntity> LanguageCorrections => Set<LanguageCorrectionEntity>();

    public DbSet<FindingAnnotationEntity> FindingAnnotations => Set<FindingAnnotationEntity>();

    public DbSet<RuleExclusionEntity> RuleExclusions => Set<RuleExclusionEntity>();

    public DbSet<AiBenchmarkEntity> AiBenchmarks => Set<AiBenchmarkEntity>();

    public DbSet<ChatConversationEntity> ChatConversations => Set<ChatConversationEntity>();

    public DbSet<ChatMessageEntity> ChatMessages => Set<ChatMessageEntity>();

    public DbSet<ChatKeptScriptEntity> ChatKeptScripts => Set<ChatKeptScriptEntity>();

    /// <summary>SQLite ne conserve pas le type de date : toutes les dates sont stockées et relues en UTC.</summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ScanEntity>(e =>
        {
            e.ToTable("Scans");
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.ToolVersion).HasMaxLength(32);
            e.Property(x => x.RulesetVersion).HasMaxLength(32);
            e.Property(x => x.AiProvider).HasMaxLength(32);
            e.Property(x => x.AiModel).HasMaxLength(128);
            e.HasIndex(x => x.StartedAtUtc);
        });

        modelBuilder.Entity<ScriptFileEntity>(e =>
        {
            e.ToTable("ScriptFiles");
            e.Property(x => x.Signature).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.SignatureSigner).HasMaxLength(256);
            e.Property(x => x.SignatureIssuer).HasMaxLength(256);
            e.Property(x => x.SignatureThumbprint).HasMaxLength(64);
            e.Property(x => x.Sha256).HasMaxLength(64).IsRequired();
            e.Property(x => x.Language).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.DetectionMethod).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.LanguageVersion).HasMaxLength(32);
            e.HasIndex(x => x.Sha256);
            e.HasIndex(x => new { x.ScanId, x.Path });
            e.HasOne(x => x.Scan).WithMany(s => s.Files).HasForeignKey(x => x.ScanId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FindingEntity>(e =>
        {
            e.ToTable("Findings");
            e.Property(x => x.RuleId).HasMaxLength(32);
            e.Property(x => x.Category).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Severity).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(x => x.RuleId);
            e.HasOne(x => x.ScriptFile).WithMany(f => f.Findings).HasForeignKey(x => x.ScriptFileId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AiAnalysisEntity>(e =>
        {
            e.ToTable("AiAnalyses");
            e.Property(x => x.Sha256).HasMaxLength(64).IsRequired();
            e.Property(x => x.Provider).HasMaxLength(32);
            e.Property(x => x.Model).HasMaxLength(128);
            e.Property(x => x.Culture).HasMaxLength(16);
            e.Property(x => x.PromptVersion).HasMaxLength(32);
            e.Property(x => x.ExamplesKey).HasMaxLength(64);
            e.Property(x => x.Risk).HasConversion<string>().HasMaxLength(16);
            e.HasIndex(x => new { x.Sha256, x.Provider, x.Model, x.Culture, x.PromptVersion }).IsUnique();
        });

        modelBuilder.Entity<LanguageCorrectionEntity>(e =>
        {
            e.ToTable("LanguageCorrections");
            e.Property(x => x.Sha256).HasMaxLength(64).IsRequired();
            e.Property(x => x.Extension).HasMaxLength(32);
            e.Property(x => x.Interpreter).HasMaxLength(64);
            e.Property(x => x.Language).HasConversion<string>().HasMaxLength(24);
            e.Property(x => x.Features).HasMaxLength(8192);
            e.Property(x => x.Sample).HasMaxLength(4096);
            e.HasIndex(x => x.Sha256).IsUnique();
        });

        modelBuilder.Entity<FindingAnnotationEntity>(e =>
        {
            e.ToTable("FindingAnnotations");
            e.Property(x => x.Key).HasMaxLength(64).IsRequired();
            e.Property(x => x.RuleId).HasMaxLength(32);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            e.Property(x => x.Comment).HasMaxLength(ScanStore.MaxCommentLength);
            e.Property(x => x.Example).HasMaxLength(ScanStore.MaxExampleLength);
            e.Property(x => x.Language).HasConversion<string>().HasMaxLength(24);
            e.HasIndex(x => x.Key).IsUnique();
        });

        modelBuilder.Entity<RuleExclusionEntity>(e =>
        {
            e.ToTable("RuleExclusions");
            e.Property(x => x.RuleId).HasMaxLength(32);
            e.Property(x => x.Reason).HasMaxLength(ScanStore.MaxReasonLength);
            e.HasIndex(x => new { x.RuleId, x.Path }).IsUnique();
        });

        modelBuilder.Entity<AiBenchmarkEntity>(e =>
        {
            e.ToTable("AiBenchmarks");
            e.Property(x => x.Provider).HasMaxLength(32);
            e.Property(x => x.Model).HasMaxLength(128);
            e.Property(x => x.Device).HasMaxLength(256);
            e.Property(x => x.ToolVersion).HasMaxLength(32);
        });

        modelBuilder.Entity<ChatConversationEntity>(e =>
        {
            e.ToTable("ChatConversations");
            e.Property(x => x.Sha256).HasMaxLength(64);
            e.Property(x => x.Title).HasMaxLength(128);
            e.HasIndex(x => x.Path);
        });

        modelBuilder.Entity<ChatMessageEntity>(e =>
        {
            e.ToTable("ChatMessages");
            e.Property(x => x.Model).HasMaxLength(128);
            e.HasOne(x => x.Conversation).WithMany(c => c.Messages).HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ChatKeptScriptEntity>(e =>
        {
            e.ToTable("ChatKeptScripts");
            e.HasKey(x => x.Path);
        });
    }
}

internal sealed class UtcDateTimeConverter()
    : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>(
        v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
