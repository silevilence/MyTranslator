using MyTranslator.Api.Data;
using MyTranslator.Api.TaskOperations;
using MyTranslator.Contracts;

namespace MyTranslator.Api.Spider;

internal sealed partial class SpiderService
{
    public async Task<SpiderChanges> RetryAsync(Guid taskId, SpiderRetry request, CancellationToken ct)
    {
        await using var operation = Lock(taskId);
        var binding = await WritableAsync(taskId, ct);
        var task = await LoadBookAsync(taskId, ct, request.ExtractionRevision);
        var state = BookState.Read(binding);
        if (state.Pending is not { } pending || pending.Payload.RequestId != request.RequestId
            || pending.Revision != task.ExtractionRevision)
            throw new SpiderException("spider_conflict", 409);
        var rows = state.Rows(task);
        return await DeliverAsync(binding, task, state, pending.SegmentIds.Select(id => rows[id]).ToArray(), pending, ct);
    }

    private static string Compare(BookRow row, RemoteParagraph? current) =>
        current is null ? "missing" : current.SourceText != row.Paragraph.Remote.SourceText || current.Status == "skipped"
            ? "source_changed" : "conflict";

    public async Task<SpiderChanges> ResolveAsync(Guid taskId, SpiderResolution request, CancellationToken ct)
    {
        if (request.Choice is not ("local" or "remote")) throw new SpiderException("spider_invalid_data");
        await using var operation = Lock(taskId);
        var binding = await WritableAsync(taskId, ct);
        var task = await LoadBookAsync(taskId, ct, request.ExtractionRevision);
        var state = BookState.Read(binding);
        state.RequireNoPendingBatch();
        if (!state.Rows(task).TryGetValue(request.SegmentId, out var row) || row.Segment.Version != request.Version)
            throw new SpiderException("segment_version_conflict", 409);
        if (row.Paragraph.Observed is not { } observed || observed.Version != request.RemoteVersion)
            throw new SpiderException("spider_conflict", 409);

        var remote = await MaterialsAsync(binding, ct);
        var current = remote.Chapters.SingleOrDefault(ch => ch.ChapterId == row.Chapter.ChapterId)?.Paragraphs
            .SingleOrDefault(p => p.ParagraphIndex == row.Paragraph.Remote.ParagraphIndex);
        var status = Compare(row, current);
        if (status != "conflict" || current!.Version != observed.Version)
        {
            row.Paragraph.Issue = status;
            row.Paragraph.Observed = status == "conflict" ? current : null;
        }
        else
        {
            var target = SpiderLayout.ReadTarget(current.TranslatedText, row.Segment.MarkupTableJson);
            if (request.Choice == "remote" && target != row.Segment.TargetText)
            {
                SegmentHistory.Record(row.Segment, "edit");
                row.Segment.TargetText = target;
                row.Segment.ConfirmationStatus = target is null ? SegmentConfirmationStatus.Pending : SegmentConfirmationStatus.Translated;
                row.Segment.Version++;
                task.LastActivityAt = DateTimeOffset.UtcNow;
                task.Status = task.Segments.All(s => s.TargetText != null) ? TranslationTaskStatus.Completed : TranslationTaskStatus.Created;
            }
            row.Paragraph.Remote = current;
            row.Paragraph.LastTarget = target;
            row.Paragraph.Observed = null;
            row.Paragraph.Issue = null;
        }
        state.Store(binding);
        await db.SaveChangesAsync(ct);
        return Changes(state, task);
    }
}
