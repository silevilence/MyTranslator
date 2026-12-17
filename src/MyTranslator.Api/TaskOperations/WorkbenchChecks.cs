using Microsoft.EntityFrameworkCore;
using MyTranslator.Api.Data;
using MyTranslator.Api.FileTasks;
using MyTranslator.Api.Terms;
using MyTranslator.Api.Translation;
using MyTranslator.Api.TranslationMemory;

namespace MyTranslator.Api.TaskOperations;

public sealed record CheckRequest(int ExtractionRevision, string? SourceLanguage, string? TargetLanguage);
public sealed record WorkItem(int Order, int Version, string Kind);
public sealed record Coverage(string Status, int CheckedSegments);

public sealed partial class WorkbenchService
{
    public async Task<object> CheckAsync(Guid id, CheckRequest request, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var task = await LoadAsync(id, request.ExtractionRevision, ct);
        var segments = await db.TranslationSegments.AsNoTracking().Include(s => s.ReviewComments)
            .Where(s => s.TaskId == id).OrderBy(s => s.Order).ToListAsync(ct);
        var failed = await FailuresAsync(task, ct);
        var terms = new List<Term>();
        var entries = new List<TranslationMemoryEntry>();
        var from = "";
        var to = "";
        var explicitPair = request.SourceLanguage is not null && request.TargetLanguage is not null;
        if (explicitPair)
        {
            terms = await TermsAsync(task, request.SourceLanguage, request.TargetLanguage, ct);
            Bcp47LanguageTag.TryNormalize(request.SourceLanguage!, out from);
            Bcp47LanguageTag.TryNormalize(request.TargetLanguage!, out to);
            entries = await db.TranslationMemoryEntries.AsNoTracking()
                .Where(e => e.SourceLanguage == from && e.TargetLanguage == to).ToListAsync(ct);
        }
        var items = new List<WorkItem>();
        foreach (var row in segments)
        {
            ct.ThrowIfCancellationRequested();
            void Add(string kind) => items.Add(new(row.Order, row.Version, kind));
            if (failed.Contains(row.Id)) Add("failed");
            if (row.TargetText is null) Add("missing");
            else
            {
                foreach (var finding in rules.Evaluate(new(row.Id, row.SourceText, row.TargetText, row.MarkupTableJson,
                    FileTaskService.SegmentFileType(task, row.SourceFileName)))) Add("rule");
                if (quantities.Differs(row.SourceText, row.TargetText, row.MarkupTableJson)) Add("quantity");
                if (terms.Count > 0)
                    foreach (var term in TermAlignmentMatcher.Match(terms, row.SourceText, row.TargetText, row.MarkupTableJson).Misalignments)
                        Add("term");
                if (entries.Count > 0 && TranslationMemoryService.HasWarning(entries, row, from, to)) Add("tm");
            }
            foreach (var comment in row.ReviewComments.Where(c => SegmentHistory.Decision(row, c) is null))
                Add(comment.Severity.ToWireValue());
        }

        var runs = await db.ReviewRuns.AsNoTracking().Where(r => r.TaskId == id && r.ExtractionRevision == task.ExtractionRevision)
            .Select(r => new { r.Id, r.CreatedAt, r.Status }).ToListAsync(ct);
        var latest = runs.MaxBy(r => (r.CreatedAt, r.Id));
        var snapshots = await db.ReviewRunSegments.AsNoTracking().Where(r => r.RunId == (latest == null ? Guid.Empty : latest.Id))
            .Select(r => new { r.SegmentId, r.Succeeded, r.SegmentVersion, r.TargetText }).ToListAsync(ct);
        var current = segments.ToDictionary(s => s.Id);
        var reviewed = snapshots.Count(r => r.Succeeded && r.SegmentVersion is not null && !SegmentHistory.ChangedSince(current[r.SegmentId], r.SegmentVersion, r.TargetText));
        var translated = segments.Count(s => s.TargetText is not null);
        var review = latest is null ? "not_run" : latest.Status switch
        {
            ReviewRunStatus.Queued or ReviewRunStatus.Processing => "processing",
            ReviewRunStatus.Failed => "failed",
            _ when snapshots.Any(r => r.SegmentVersion is null) => "unknown",
            _ when snapshots.Any(r => SegmentHistory.ChangedSince(current[r.SegmentId], r.SegmentVersion, r.TargetText)) => "stale",
            _ when reviewed < translated => "partial",
            _ => "completed"
        };
        var skipped = new Coverage("not_run", 0);
        var complete = new Coverage("completed", translated);
        var coverage = new
        {
            Rule = new Coverage("completed", segments.Count), Quantity = complete,
            Term = explicitPair && task.GlossaryId is not null ? complete : skipped,
            Tm = explicitPair ? complete : skipped, Review = new Coverage(review, reviewed)
        };
        await tx.CommitAsync(ct);
        return new
        {
            task.ExtractionRevision, CheckedAt = DateTimeOffset.UtcNow, TotalCount = segments.Count,
            AffectedSegments = items.Select(x => x.Order).Distinct().Count(), ItemCount = items.Count,
            Counts = items.GroupBy(x => x.Kind).ToDictionary(g => g.Key, g => g.Count()), Coverage = coverage, Items = items
        };
    }
}
