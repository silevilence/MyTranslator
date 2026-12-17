using Microsoft.EntityFrameworkCore;
using MyTranslator.Api.Data;
using MyTranslator.Api.FileTasks;
using MyTranslator.Api.Rules;
using MyTranslator.Api.Terms;
using MyTranslator.Api.Translation;

namespace MyTranslator.Api.TaskOperations;

public sealed record SyncRequest(int ExtractionRevision, SegmentVersion Source, IReadOnlyList<SegmentVersion> Items);
public sealed record ReferenceQuery(int ExtractionRevision, int Version, string? SourceLanguage, string? TargetLanguage);
public sealed record LocateRequest(int ExtractionRevision, int Order = 0, int Direction = 0,
    string? Source = null, string? Target = null, string? File = null, string? Status = null,
    string? Severity = null, string? Issue = null, string? SourceLanguage = null, string? TargetLanguage = null);

public sealed record SegmentWindow(int ExtractionRevision, int TotalCount, int MatchCount, int Position,
    int? Order, IReadOnlyList<SegmentResponse> Items);

public sealed partial class WorkbenchService(AppDbContext db, RuleEngine rules, QuantityCheck quantities)
{
    private async Task<TranslationTask> LoadAsync(Guid id, int revision, CancellationToken ct)
    {
        var task = await db.TranslationTasks.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, ct)
            ?? throw new SegmentEditingException("task_not_found", 404);
        if (task.ExtractionRevision != revision) throw new SegmentEditingException("extraction_revision_changed", 409);
        return task;
    }

    private async Task<List<Term>> TermsAsync(TranslationTask task, string? source, string? target, CancellationToken ct)
    {
        if (!Bcp47LanguageTag.TryNormalize(source ?? "", out var from) ||
            !Bcp47LanguageTag.TryNormalize(target ?? "", out var to) || from == to)
            throw new SegmentEditingException("invalid_language_tag", 400);
        return await db.Terms.AsNoTracking().Where(t => t.GlossaryId == task.GlossaryId &&
            t.SourceLanguage == from && t.TargetLanguage == to).ToListAsync(ct);
    }

    private async Task<HashSet<Guid>> FailuresAsync(TranslationTask task, CancellationToken ct)
    {
        var translations = await db.TranslationRuns.Where(r => r.TaskId == task.Id && r.ExtractionRevision == task.ExtractionRevision)
            .Select(r => new { r.Id, r.CreatedAt }).ToListAsync(ct);
        var reviews = await db.ReviewRuns.Where(r => r.TaskId == task.Id && r.ExtractionRevision == task.ExtractionRevision)
            .Select(r => new { r.Id, r.CreatedAt }).ToListAsync(ct);
        var tr = translations.MaxBy(r => (r.CreatedAt, r.Id))?.Id;
        var review = reviews.MaxBy(r => (r.CreatedAt, r.Id))?.Id;
        return await db.TranslationRunFailures.Where(f => f.RunId == tr).Select(f => f.SegmentId)
            .Union(db.ReviewRunFailures.Where(f => f.RunId == review).Select(f => f.SegmentId)).ToHashSetAsync(ct);
    }

    public async Task<object> ReferencesAsync(Guid id, Guid segmentId, ReferenceQuery request, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var task = await LoadAsync(id, request.ExtractionRevision, ct);
        var row = await db.TranslationSegments.AsNoTracking().SingleOrDefaultAsync(s => s.Id == segmentId && s.TaskId == id, ct)
            ?? throw new SegmentEditingException("segment_not_found", 404);
        if (request.Version != row.Version) throw new SegmentEditingException("segment_version_conflict", 409);
        var terms = request.SourceLanguage is not null && request.TargetLanguage is not null
            ? await TermsAsync(task, request.SourceLanguage, request.TargetLanguage, ct) : [];
        var hits = terms.Select(term => new
        {
            term.SourceTerm, term.TargetTerm,
            Count = TermAlignmentMatcher.CountSourceOccurrences(row.SourceText, row.MarkupTableJson, term.SourceTerm, term.CaseSensitive),
            Aligned = TermAlignmentMatcher.Match([term], row.SourceText, row.TargetText ?? "", row.MarkupTableJson).Misalignments.Count == 0
        }).Where(t => t.Count > 0).ToArray();
        var rows = await db.TranslationSegments.AsNoTracking().Where(s => s.TaskId == id && s.SourceText == row.SourceText)
            .OrderBy(s => s.Order).ToListAsync(ct);
        var neighbors = rows.SelectMany(s => new[] { s.Order - 1, s.Order + 1 }).Distinct().ToArray();
        var context = await db.TranslationSegments.AsNoTracking().Where(s => s.TaskId == id && neighbors.Contains(s.Order))
            .ToDictionaryAsync(s => s.Order, s => s.SourceText, ct);
        var repeats = rows.Select(s => new
        {
            s.Id, s.Order, s.Version, s.SourceFileName, s.TargetText, Before = context.GetValueOrDefault(s.Order - 1),
            After = context.GetValueOrDefault(s.Order + 1), Compatible = s.MarkupTableJson == row.MarkupTableJson,
            Confirmed = s.ConfirmationStatus == SegmentConfirmationStatus.Confirmed
        }).ToArray();
        await tx.CommitAsync(ct);
        return new { task.GlossaryId, Hits = hits, Repeats = repeats };
    }

    public async Task<SegmentWindow> LocateAsync(Guid id, LocateRequest query, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var task = await LoadAsync(id, query.ExtractionRevision, ct);
        if (query.Direction is < -1 or > 1 || query.Status is not (null or "" or "unconfirmed" or "pending" or "translated" or "confirmed")
            || query.Severity is not (null or "" or "high" or "medium" or "low")
            || query.Issue is not (null or "" or "failed" or "term" or "rule" or "quantity"))
            throw new SegmentEditingException("invalid_search", 400);

        var set = db.TranslationSegments.AsNoTracking().Where(s => s.TaskId == id);
        var count = await set.CountAsync(ct);
        var candidates = set;
        if (!string.IsNullOrEmpty(query.File)) candidates = candidates.Where(s => s.SourceFileName == query.File);
        if (query.Status == "unconfirmed") candidates = candidates.Where(s => s.ConfirmationStatus != SegmentConfirmationStatus.Confirmed);
        else if (!string.IsNullOrEmpty(query.Status))
        {
            var status = SegmentConfirmationStatusExtensions.ParseWireValue(query.Status);
            candidates = candidates.Where(s => s.ConfirmationStatus == status);
        }
        if (!string.IsNullOrEmpty(query.Severity))
        {
            var level = ReviewSeverityExtensions.ParseWireValue(query.Severity);
            var ids = (await candidates.Include(s => s.ReviewComments).ToListAsync(ct))
                .Where(s => s.ReviewComments.Any(c => c.Severity == level && SegmentHistory.Decision(s, c) is null))
                .Select(s => s.Id).ToArray();
            candidates = candidates.Where(s => ids.Contains(s.Id));
        }
        var failed = query.Issue == "failed" ? await FailuresAsync(task, ct) : [];
        var terms = query.Issue == "term" ? await TermsAsync(task, query.SourceLanguage, query.TargetLanguage, ct) : [];
        bool Matches(TranslationSegment s)
        {
            if (!string.IsNullOrEmpty(query.Source) && !s.SourceText.Contains(query.Source, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrEmpty(query.Target) && s.TargetText?.Contains(query.Target, StringComparison.OrdinalIgnoreCase) != true) return false;
            return query.Issue switch
            {
                "quantity" => quantities.Differs(s.SourceText, s.TargetText, s.MarkupTableJson),
                "failed" => failed.Contains(s.Id),
                "rule" => s.TargetText is not null && rules.Evaluate(new(s.Id, s.SourceText, s.TargetText, s.MarkupTableJson,
                    FileTaskService.SegmentFileType(task, s.SourceFileName))).Count > 0,
                "term" => s.TargetText is not null && TermAlignmentMatcher.Match(terms, s.SourceText, s.TargetText, s.MarkupTableJson).Misalignments.Count > 0,
                _ => true
            };
        }

        var sorted = candidates.OrderBy(s => s.Order);
        var orders = string.IsNullOrEmpty(query.Source) && string.IsNullOrEmpty(query.Target) && string.IsNullOrEmpty(query.Issue)
            ? await sorted.Select(s => s.Order).ToListAsync(ct)
            : (await sorted.ToListAsync(ct)).Where(Matches).Select(s => s.Order).ToList();
        if (orders.Count == 0) return new(task.ExtractionRevision, count, 0, 0, null, []);
        var index = query.Direction < 0 ? orders.FindLastIndex(n => n < query.Order)
            : orders.FindIndex(n => n > query.Order || query.Direction == 0 && n == query.Order);
        if (index < 0) index = query.Direction < 0 ? orders.Count - 1 : 0;
        var order = orders[index];
        var rows = await set.Where(s => s.Order >= order - 10 && s.Order <= order + 10)
            .Include(s => s.ReviewComments).OrderBy(s => s.Order).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return new(task.ExtractionRevision, count, orders.Count, index + 1, order, rows.Select(FileTaskService.ToResponse).ToArray());
    }
}

public static class WorkbenchEndpoints
{
    public static void MapWorkbenchEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/tasks/{id:guid}/position", (Guid id, int extractionRevision, WorkbenchService service, CancellationToken ct)
            => service.ReadPositionAsync(id, extractionRevision, ct));
        app.MapPut("/api/tasks/{id:guid}/position", (Guid id, WorkPosition request, SegmentEditingService editing,
            TaskOperationLock taskLock, WorkbenchService service, CancellationToken ct)
            => service.SavePositionAsync(id, request, editing, taskLock, ct));
        app.MapGet("/api/tasks/{id:guid}/segments/{segmentId:guid}/history", (Guid id, Guid segmentId, int extractionRevision,
            SegmentHistory history, CancellationToken ct) => history.ReadAsync(id, segmentId, extractionRevision, ct));
        app.MapPut("/api/tasks/{id:guid}/segments/{segmentId:guid}/decision", (Guid id, Guid segmentId, DecisionRequest request,
            SegmentHistory history, CancellationToken ct) => history.DecideAsync(id, segmentId, request, ct));
        app.MapPost("/api/tasks/{id:guid}/segments/{segmentId:guid}/references", (Guid id, Guid segmentId,
            ReferenceQuery query, WorkbenchService service, CancellationToken ct) => service.ReferencesAsync(id, segmentId, query, ct));
        app.MapPost("/api/tasks/{id:guid}/synchronize", (Guid id, SyncRequest request, SegmentEditingService service,
            CancellationToken ct) => service.SynchronizeAsync(id, request, ct));
        app.MapPost("/api/tasks/{id:guid}/checks", (Guid id, CheckRequest request, WorkbenchService service, CancellationToken ct)
            => service.CheckAsync(id, request, ct));
        app.MapPost("/api/tasks/{id:guid}/locate", (Guid id, LocateRequest query, WorkbenchService service, CancellationToken ct)
            => service.LocateAsync(id, query, ct));
    }
}
