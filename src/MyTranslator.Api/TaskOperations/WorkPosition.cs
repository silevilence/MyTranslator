using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MyTranslator.Api.Data;
using MyTranslator.Api.Translation;

namespace MyTranslator.Api.TaskOperations;

public sealed record WorkPosition(int ExtractionRevision, int Version, int Order, string SourceLanguage, string TargetLanguage);

public sealed partial class WorkbenchService
{
    private static WorkPosition? CurrentPosition(TranslationTask task) =>
        task.WorkPositionJson is { } json && JsonSerializer.Deserialize<WorkPosition>(json) is { } pos
            && pos.ExtractionRevision == task.ExtractionRevision ? pos : null;

    public async Task<object> ReadPositionAsync(Guid id, int revision, CancellationToken ct)
    {
        var position = CurrentPosition(await LoadAsync(id, revision, ct));
        return new { Version = position?.Version ?? 0, Position = position };
    }

    public async Task<object> SavePositionAsync(Guid id, WorkPosition request, SegmentEditingService editing,
        TaskOperationLock taskLock, CancellationToken ct)
    {
        if (!Bcp47LanguageTag.TryNormalize(request.SourceLanguage ?? "", out var from) ||
            !Bcp47LanguageTag.TryNormalize(request.TargetLanguage ?? "", out var to) || from == to)
            throw new SegmentEditingException("invalid_language_tag", 400);
        await using var operation = taskLock.TryAcquire(id) ?? throw new SegmentEditingException("task_busy", 409);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var task = await editing.LoadTaskAsync(id, request.ExtractionRevision, ct);
        if ((CurrentPosition(task)?.Version ?? 0) != request.Version)
            throw new SegmentEditingException("position_changed", 409);
        if (!await db.TranslationSegments.AnyAsync(s => s.TaskId == id && s.Order == request.Order, ct))
            throw new SegmentEditingException("segment_not_found", 404);
        var position = request with { SourceLanguage = from, TargetLanguage = to, Version = request.Version + 1 };
        task.WorkPositionJson = JsonSerializer.Serialize(position);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new { position.Version, Position = position };
    }
}
