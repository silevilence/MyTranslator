using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using MyTranslator.Api.Data;
using MyTranslator.Api.FileTasks;
using MyTranslator.Api.Rules;

namespace MyTranslator.Api.TaskOperations;

public sealed record DecisionRequest(int ExtractionRevision, int Version, Guid RunId, int Position,
    [property: JsonRequired] string? Decision);

public sealed class SegmentHistory(AppDbContext db, TaskOperationLock taskLock, SegmentEditingService editing, QuantityCheck quantity)
{
    private sealed record PriorEdit(int Version, string? TargetText, string Action);
    private sealed record Choice(Guid RunId, int Position, int Version, string Value);

    private static List<PriorEdit> Edits(TranslationSegment row) =>
        JsonSerializer.Deserialize<List<PriorEdit>>(row.HistoryJson ?? "[]")!;

    private static List<Choice> Choices(TranslationSegment row) =>
        JsonSerializer.Deserialize<List<Choice>>(row.DecisionsJson ?? "[]")!;

    internal static bool ChangedSince(TranslationSegment row, int? version, string? reviewed) =>
        row.TargetText != reviewed || version < row.Version &&
            Edits(row).Any(e => e.Version >= version && (e.Action == "source_revision" || e.TargetText != reviewed));

    internal static void Record(TranslationSegment row, string action)
    {
        var edits = Edits(row);
        edits.Add(new(row.Version, row.TargetText, action));
        row.HistoryJson = JsonSerializer.Serialize(edits);
    }

    internal static string? Decision(TranslationSegment row, ReviewComment comment) =>
        row.DecisionsJson is null ? null : Choices(row).FirstOrDefault(choice =>
            choice.Version == row.Version && choice.RunId == comment.RunId && choice.Position == comment.Position)?.Value;

    public async Task<object> ReadAsync(Guid id, Guid segmentId, int revision, CancellationToken ct)
    {
        var row = await db.TranslationSegments.AsNoTracking().Include(s => s.Task).Include(s => s.ReviewComments)
            .SingleOrDefaultAsync(s => s.TaskId == id && s.Id == segmentId, ct)
            ?? throw new SegmentEditingException("segment_not_found", 404);
        if (revision != row.Task.ExtractionRevision) throw new SegmentEditingException("extraction_revision_changed", 409);
        var runs = await db.ReviewRunSegments.AsNoTracking().Where(r => r.SegmentId == segmentId)
            .Select(r => new { r.RunId, r.SegmentVersion, r.TargetText, r.Processed, r.Succeeded, r.CommentsJson, r.Run.CreatedAt })
            .ToListAsync(ct);
        var reviews = runs.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.RunId).Select(r => new
        {
            r.RunId, Version = r.SegmentVersion, r.TargetText,
            State = !r.Processed ? "processing" : !r.Succeeded ? "failed" : r.SegmentVersion is null ? "unknown"
                : ChangedSince(row, r.SegmentVersion, r.TargetText) ? "modified" : "current",
            Comments = r.CommentsJson is null
                ? row.ReviewComments.Where(c => c.RunId == r.RunId).OrderBy(c => c.Position)
                    .Select(c => new ReviewCommentResponse(c.Severity.ToWireValue(), c.Issue, c.Suggestion)).ToArray()
                : JsonSerializer.Deserialize<ReviewCommentResponse[]>(r.CommentsJson)
        });
        return new
        {
            row.Version, row.TargetText, Edits = Edits(row), Reviews = reviews,
            QuantityDiffers = quantity.Differs(row.SourceText, row.TargetText, row.MarkupTableJson)
        };
    }

    public async Task<SegmentResponse> DecideAsync(Guid id, Guid segmentId, DecisionRequest request, CancellationToken ct)
    {
        if (request.Decision is not (null or "keep" or "handled")) throw new SegmentEditingException("invalid_decision", 400);
        await using var operation = taskLock.TryAcquire(id) ?? throw new SegmentEditingException("task_busy", 409);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var task = await editing.LoadTaskAsync(id, request.ExtractionRevision, ct);
        var row = await db.TranslationSegments.Include(s => s.ReviewComments)
            .SingleOrDefaultAsync(s => s.TaskId == id && s.Id == segmentId, ct)
            ?? throw new SegmentEditingException("segment_not_found", 404);
        if (row.Version != request.Version || !row.ReviewComments.Any(c => c.RunId == request.RunId && c.Position == request.Position))
            throw new SegmentEditingException("segment_version_conflict", 409);
        var choices = Choices(row);
        choices.RemoveAll(c => c.Position == request.Position && c.RunId == request.RunId && c.Version == request.Version);
        if (request.Decision is not null) choices.Add(new(request.RunId, request.Position, row.Version, request.Decision));
        row.DecisionsJson = JsonSerializer.Serialize(choices);
        task.LastActivityAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return FileTaskService.ToResponse(row);
    }
}
