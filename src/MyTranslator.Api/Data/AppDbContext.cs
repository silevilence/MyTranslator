using Microsoft.EntityFrameworkCore;

namespace MyTranslator.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();
    public DbSet<TranslationTask> TranslationTasks => Set<TranslationTask>();
    public DbSet<SpiderBinding> SpiderBindings => Set<SpiderBinding>();
    public DbSet<TranslationSegment> TranslationSegments => Set<TranslationSegment>();
    public DbSet<ProtectedBlock> ProtectedBlocks => Set<ProtectedBlock>();
    public DbSet<TranslationRun> TranslationRuns => Set<TranslationRun>();
    public DbSet<TranslationRunFailure> TranslationRunFailures => Set<TranslationRunFailure>();
    public DbSet<ReviewRun> ReviewRuns => Set<ReviewRun>();
    public DbSet<ReviewRunSegment> ReviewRunSegments => Set<ReviewRunSegment>();
    public DbSet<ReviewRunFailure> ReviewRunFailures => Set<ReviewRunFailure>();
    public DbSet<ReviewComment> ReviewComments => Set<ReviewComment>();
    public DbSet<AiProvider> Providers => Set<AiProvider>();
    public DbSet<AiModel> Models => Set<AiModel>();
    public DbSet<Glossary> Glossaries => Set<Glossary>();
    public DbSet<Term> Terms => Set<Term>();
    public DbSet<TranslationMemoryEntry> TranslationMemoryEntries => Set<TranslationMemoryEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var token = modelBuilder.Entity<ApiToken>();
        token.ToTable("ApiTokens");
        token.HasKey(entity => entity.Id);
        token.Property(entity => entity.Name).HasMaxLength(100).IsRequired();
        token.Property(entity => entity.TokenHash).HasMaxLength(64).IsRequired();
        token.Property(entity => entity.TokenPrefix).HasMaxLength(15).IsRequired();
        token.HasIndex(entity => entity.TokenHash).IsUnique();

        var task = modelBuilder.Entity<TranslationTask>();
        task.ToTable("TranslationTasks");
        task.HasKey(entity => entity.Id);
        task.Property(entity => entity.Status)
            .HasConversion(
                status => status.ToWireValue(),
                value => TranslationTaskStatusExtensions.ParseWireValue(value))
            .HasMaxLength(20)
            .IsRequired();
        task.Property(entity => entity.SourceKind).HasMaxLength(20).IsRequired();
        task.Property(entity => entity.FileName).HasMaxLength(255).IsRequired();
        task.Property(entity => entity.MediaType).HasMaxLength(100).IsRequired();
        task.Property(entity => entity.FileType).HasMaxLength(20).IsRequired();
        task.Property(entity => entity.OriginalEncoding).HasMaxLength(50);
        task.Property(entity => entity.SourceBytes).IsRequired();
        task.Property(entity => entity.ReconstructionTemplate).IsRequired();

        var spider = modelBuilder.Entity<SpiderBinding>();
        spider.HasKey(b => b.TaskId);
        spider.HasOne<TranslationTask>().WithOne().HasForeignKey<SpiderBinding>(b => b.TaskId).OnDelete(DeleteBehavior.Cascade);
        spider.HasIndex(b => new { b.ServiceUrl, b.RemoteId }).IsUnique();

        var segment = modelBuilder.Entity<TranslationSegment>();
        segment.ToTable("TranslationSegments");
        segment.HasKey(entity => entity.Id);
        segment.Property(entity => entity.SourceText).IsRequired();
        segment.Property(entity => entity.ConfirmationStatus)
            .HasConversion(
                status => status.ToWireValue(),
                value => SegmentConfirmationStatusExtensions.ParseWireValue(value))
            .HasMaxLength(20)
            .IsRequired();
        segment.Property(entity => entity.MarkupTableJson).IsRequired();
        segment.Property(entity => entity.TemplateToken).HasMaxLength(80).IsRequired();
        segment.HasIndex(entity => new { entity.TaskId, entity.Order }).IsUnique();
        segment.HasOne(entity => entity.Task)
            .WithMany(entity => entity.Segments)
            .HasForeignKey(entity => entity.TaskId)
            .OnDelete(DeleteBehavior.Cascade);

        var protectedBlock = modelBuilder.Entity<ProtectedBlock>();
        protectedBlock.ToTable("ProtectedBlocks");
        protectedBlock.HasKey(entity => entity.Id);
        protectedBlock.Property(entity => entity.Type).HasMaxLength(50).IsRequired();
        protectedBlock.Property(entity => entity.PreviewText).IsRequired();
        protectedBlock.Property(entity => entity.ContentHash).HasMaxLength(71).IsRequired();
        protectedBlock.HasIndex(entity => new { entity.TaskId, entity.SourceUnitOrder }).IsUnique();
        protectedBlock.HasOne(entity => entity.Task)
            .WithMany(entity => entity.ProtectedBlocks)
            .HasForeignKey(entity => entity.TaskId)
            .OnDelete(DeleteBehavior.Cascade);

        var run = modelBuilder.Entity<TranslationRun>();
        run.ToTable("TranslationRuns");
        run.HasKey(entity => entity.Id);
        run.Property(entity => entity.TranslationMessageFormat).HasMaxLength(40).HasDefaultValue("general").IsRequired();
        run.Property(entity => entity.Status)
            .HasConversion(
                status => status.ToWireValue(),
                value => TranslationRunStatusExtensions.ParseWireValue(value))
            .HasMaxLength(20)
            .IsRequired();
        run.Property(entity => entity.SourceLanguage).HasMaxLength(50);
        run.Property(entity => entity.TargetLanguage).HasMaxLength(50).IsRequired();
        run.Property(entity => entity.FailureCode).HasMaxLength(80);
        run.HasIndex(entity => entity.ActiveTaskLockId)
            .IsUnique()
            .HasDatabaseName("IX_TranslationRuns_ActiveTaskId")
            .HasFilter("\"ActiveTaskId\" IS NOT NULL");
        run.HasIndex(entity => new { entity.TaskId, entity.CreatedAt });
        run.HasOne(entity => entity.Task)
            .WithMany(entity => entity.TranslationRuns)
            .HasForeignKey(entity => entity.TaskId)
            .OnDelete(DeleteBehavior.Cascade);

        var failure = modelBuilder.Entity<TranslationRunFailure>();
        failure.ToTable("TranslationRunFailures");
        failure.HasKey(entity => entity.Id);
        failure.Property(entity => entity.Code).HasMaxLength(80).IsRequired();
        failure.HasIndex(entity => new { entity.RunId, entity.SegmentOrder }).IsUnique();
        failure.HasOne(entity => entity.Run)
            .WithMany(entity => entity.Failures)
            .HasForeignKey(entity => entity.RunId)
            .OnDelete(DeleteBehavior.Cascade);

        var reviewRun = modelBuilder.Entity<ReviewRun>();
        reviewRun.ToTable("ReviewRuns");
        reviewRun.HasKey(entity => entity.Id);
        reviewRun.Property(entity => entity.Status)
            .HasConversion(
                status => status.ToWireValue(),
                value => ReviewRunStatusExtensions.ParseWireValue(value))
            .HasMaxLength(20)
            .IsRequired();
        reviewRun.Property(entity => entity.SourceLanguage).HasMaxLength(50);
        reviewRun.Property(entity => entity.TargetLanguage).HasMaxLength(50).IsRequired();
        reviewRun.Property(entity => entity.TermSnapshotJson).IsRequired();
        reviewRun.Property(entity => entity.FailureCode).HasMaxLength(80);
        reviewRun.HasIndex(entity => entity.ActiveTaskLockId)
            .IsUnique()
            .HasDatabaseName("IX_ReviewRuns_ActiveTaskId")
            .HasFilter("\"ActiveTaskId\" IS NOT NULL");
        reviewRun.HasIndex(entity => new { entity.TaskId, entity.CreatedAt });
        reviewRun.HasOne(entity => entity.Task)
            .WithMany(entity => entity.ReviewRuns)
            .HasForeignKey(entity => entity.TaskId)
            .OnDelete(DeleteBehavior.Cascade);

        var reviewRunSegment = modelBuilder.Entity<ReviewRunSegment>();
        reviewRunSegment.ToTable("ReviewRunSegments");
        reviewRunSegment.HasKey(entity => new { entity.RunId, entity.SegmentId });
        reviewRunSegment.Property(entity => entity.SourceText).IsRequired();
        reviewRunSegment.Property(entity => entity.TargetText).IsRequired();
        reviewRunSegment.Property(entity => entity.MarkupTableJson).IsRequired();
        reviewRunSegment.HasIndex(entity => new { entity.RunId, entity.SegmentOrder }).IsUnique();
        reviewRunSegment.HasOne(entity => entity.Run)
            .WithMany(entity => entity.Segments)
            .HasForeignKey(entity => entity.RunId)
            .OnDelete(DeleteBehavior.Cascade);
        reviewRunSegment.HasOne(entity => entity.Segment)
            .WithMany(entity => entity.ReviewRunSegments)
            .HasForeignKey(entity => entity.SegmentId)
            .OnDelete(DeleteBehavior.Cascade);

        var reviewFailure = modelBuilder.Entity<ReviewRunFailure>();
        reviewFailure.ToTable("ReviewRunFailures");
        reviewFailure.HasKey(entity => entity.Id);
        reviewFailure.Property(entity => entity.Code).HasMaxLength(80).IsRequired();
        reviewFailure.HasIndex(entity => new { entity.RunId, entity.SegmentOrder }).IsUnique();
        reviewFailure.HasOne(entity => entity.Run)
            .WithMany(entity => entity.Failures)
            .HasForeignKey(entity => entity.RunId)
            .OnDelete(DeleteBehavior.Cascade);

        var reviewComment = modelBuilder.Entity<ReviewComment>();
        reviewComment.ToTable("ReviewComments");
        reviewComment.HasKey(entity => entity.Id);
        reviewComment.Property(entity => entity.Severity)
            .HasConversion(
                severity => severity.ToWireValue(),
                value => ReviewSeverityExtensions.ParseWireValue(value))
            .HasMaxLength(10)
            .IsRequired();
        reviewComment.Property(entity => entity.Issue).IsRequired();
        reviewComment.HasIndex(entity => new { entity.SegmentId, entity.Position });
        reviewComment.HasOne(entity => entity.Run)
            .WithMany(entity => entity.Comments)
            .HasForeignKey(entity => entity.RunId)
            .OnDelete(DeleteBehavior.Cascade);
        reviewComment.HasOne(entity => entity.Segment)
            .WithMany(entity => entity.ReviewComments)
            .HasForeignKey(entity => entity.SegmentId)
            .OnDelete(DeleteBehavior.Cascade);

        var provider = modelBuilder.Entity<AiProvider>();
        provider.ToTable("Providers");
        provider.HasKey(entity => entity.Id);
        provider.Property(entity => entity.Name).HasMaxLength(200).IsRequired();
        provider.Property(entity => entity.Kind).HasMaxLength(30).IsRequired();
        provider.Property(entity => entity.BaseUrl).HasMaxLength(2000);
        provider.Property(entity => entity.ApiKey);
        provider.HasIndex(entity => entity.IsDefault)
            .IsUnique()
            .HasFilter("\"IsDefault\" = 1");
        provider.HasIndex(entity => entity.CreatedAt);

        var model = modelBuilder.Entity<AiModel>();
        model.ToTable("Models");
        model.HasKey(entity => entity.Id);
        model.Property(entity => entity.TranslationMessageFormat).HasMaxLength(40).HasDefaultValue("general").IsRequired();
        model.Property(entity => entity.ModelId).HasMaxLength(500).IsRequired();
        model.Property(entity => entity.DisplayName).HasMaxLength(200).IsRequired();
        model.HasIndex(entity => new { entity.ProviderId, entity.ModelId }).IsUnique();
        model.HasIndex(entity => entity.ProviderId)
            .IsUnique()
            .HasFilter("\"IsDefault\" = 1");
        model.HasIndex(entity => entity.CreatedAt);
        model.HasOne(entity => entity.Provider)
            .WithMany(entity => entity.Models)
            .HasForeignKey(entity => entity.ProviderId)
            .OnDelete(DeleteBehavior.Cascade);

        var glossary = modelBuilder.Entity<Glossary>();
        glossary.ToTable("Glossaries");
        glossary.HasKey(entity => entity.Id);
        glossary.Property(entity => entity.Name).HasMaxLength(100).IsRequired();
        glossary.Property(entity => entity.Version).IsConcurrencyToken();
        task.Property(entity => entity.ReferenceVersion).IsConcurrencyToken();
        task.HasIndex(entity => entity.GlossaryId);

        var term = modelBuilder.Entity<Term>();
        term.ToTable("Terms");
        term.HasKey(entity => entity.Id);
        term.Property(entity => entity.SourceTerm).HasMaxLength(1000).IsRequired();
        term.Property(entity => entity.SourceTermKey).HasMaxLength(1000).IsRequired();
        term.Property(entity => entity.TargetTerm).HasMaxLength(1000).IsRequired();
        term.Property(entity => entity.SourceLanguage).HasMaxLength(50).IsRequired();
        term.Property(entity => entity.TargetLanguage).HasMaxLength(50).IsRequired();
        term.Property(entity => entity.Notes).HasMaxLength(4000);
        term.Property(entity => entity.UpdatedAtSortKey).HasMaxLength(40).IsRequired();
        term.Property(entity => entity.Version).IsConcurrencyToken();
        term.HasIndex(entity => new
        {
            entity.GlossaryId,
            entity.SourceLanguage,
            entity.TargetLanguage,
            entity.SourceTermKey
        }).IsUnique();
        term.HasIndex(entity => new { entity.UpdatedAtSortKey, entity.Id })
            .IsDescending(true, false);

        var translationMemoryEntry = modelBuilder.Entity<TranslationMemoryEntry>();
        translationMemoryEntry.ToTable("TranslationMemoryEntries");
        translationMemoryEntry.HasKey(entity => entity.Id);
        translationMemoryEntry.Property(entity => entity.ContentKey).HasMaxLength(64).IsRequired();
        translationMemoryEntry.Property(entity => entity.SourceText).IsRequired();
        translationMemoryEntry.Property(entity => entity.TargetText).IsRequired();
        translationMemoryEntry.Property(entity => entity.SourceLanguage).HasMaxLength(50).IsRequired();
        translationMemoryEntry.Property(entity => entity.TargetLanguage).HasMaxLength(50).IsRequired();
        translationMemoryEntry.Property(entity => entity.MarkupTableJson).IsRequired();
        translationMemoryEntry.Property(entity => entity.Origin).HasMaxLength(30).IsRequired();
        translationMemoryEntry.Property(entity => entity.CreatedAtSortKey).HasMaxLength(40).IsRequired();
        translationMemoryEntry.HasIndex(entity => entity.ContentKey).IsUnique();
        translationMemoryEntry.HasIndex(entity => new
        {
            entity.SourceLanguage,
            entity.TargetLanguage,
            entity.CreatedAtSortKey,
            entity.Id
        }).IsDescending(false, false, true, false);
    }
}
