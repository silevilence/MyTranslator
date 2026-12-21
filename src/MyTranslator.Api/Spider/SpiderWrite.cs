using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MyTranslator.Api.Data;
using MyTranslator.Api.FileTasks;
using MyTranslator.Api.Rules;
using MyTranslator.Contracts;

namespace MyTranslator.Api.Spider;

internal sealed record BookRow(BookChapter Chapter, BookParagraph Paragraph, TranslationSegment Segment);
internal sealed record SegmentUpdate(string ChapterId, int ParagraphIndex, string Version, string TranslatedText);
internal sealed record RemoteBatch(Guid RequestId, SegmentUpdate[] Items);
internal sealed record OutgoingBatch(int Revision, RemoteBatch Payload, Guid[] SegmentIds, string[] LocalTargets);
internal sealed record ReceiptItem(int Index, string Status, string? ChapterId, int? ParagraphIndex);
internal sealed record SegmentReceipt(ReceiptItem[] Results);

internal sealed partial class BookState
{
    public SpiderResult[] Results { get; set; } = [];
    public OutgoingBatch? Pending { get; set; }

    public void RequireNoPendingBatch()
    {
        if (Pending is not null) throw new SpiderException("spider_receipt_pending", 409);
    }

    public Dictionary<Guid, BookRow> Rows(TranslationTask task)
    {
        var segments = task.Segments.ToDictionary(s => s.Id);
        var rows = new Dictionary<Guid, BookRow>();
        foreach (var chapter in Chapters)
            foreach (var paragraph in chapter.Paragraphs)
                if (paragraph.SegmentId is { } id)
                    rows.Add(id, new BookRow(chapter, paragraph, segments[id]));
        return rows;
    }
}

internal sealed partial class SpiderService
{
    private async Task<TranslationTask> LoadBookAsync(Guid taskId, CancellationToken ct, int? revision = null)
    {
        var task = await db.TranslationTasks.Include(t => t.Segments).SingleAsync(t => t.Id == taskId, ct);
        if (revision.HasValue && revision != task.ExtractionRevision)
            throw new SpiderException("extraction_revision_changed", 409);
        return task;
    }

    public async Task<SpiderChanges> ChangesAsync(Guid taskId, CancellationToken ct)
    {
        await using var operation = Lock(taskId);
        var binding = await BindingAsync(taskId, ct);
        return Changes(BookState.Read(binding), await LoadBookAsync(taskId, ct));
    }

    private static SpiderChanges Changes(BookState state, TranslationTask task)
    {
        var chapters = state.Chapters.Select((c, i) => (c.ChapterId, Order: i + 1)).ToDictionary(c => c.ChapterId, c => c.Order);
        var items = state.Rows(task).Values.Where(Changed).Select(row =>
        {
            return new SpiderChange(row.Segment.Id, row.Segment.Version, row.Chapter.Title, row.Chapter.ChapterId,
                chapters[row.Chapter.ChapterId], row.Paragraph.Remote.ParagraphIndex, row.Segment.Order, Render(row.Segment),
                row.Paragraph.Issue ?? "ready", row.Paragraph.Observed?.TranslatedText, row.Paragraph.Observed?.Version);
        }).ToArray();
        return new(task.ExtractionRevision, items, state.Results, state.Pending is { } batch
            ? new SpiderPending(batch.Payload.RequestId, batch.SegmentIds.Length) : null);
    }

    private static bool Changed(BookRow row) =>
        row.Segment.TargetText is not null &&
        (row.Segment.TargetText != row.Paragraph.LastTarget || row.Paragraph.Issue is "conflict" or "source_changed" or "missing");

    private static string Render(TranslationSegment segment)
    {
        var context = new TranslationRuleContext(segment.Id, segment.SourceText, segment.TargetText, segment.MarkupTableJson, "markdown");
        if (new PlaceholderIntegrityRule().Evaluate(context) is not null)
            throw new SpiderException("placeholder_integrity_violation");
        try
        {
            return FileTaskService.RestoreMarkup(segment.TargetText!, segment.SourceText, segment.MarkupTableJson);
        }
        catch (InvalidFileTaskRequestException) { throw new SpiderException("placeholder_integrity_violation"); }
    }

    public async Task<SpiderChanges> SubmitAsync(Guid taskId, SpiderSubmit request, CancellationToken ct)
    {
        if (request.Items is not { Length: > 0 and <= 100 } || request.Items.Any(i => i is null)
            || request.Items.DistinctBy(i => i.SegmentId).Count() != request.Items.Length)
            throw new SpiderException("spider_invalid_data");
        await using var operation = Lock(taskId);
        var binding = await WritableAsync(taskId, ct);
        var task = await LoadBookAsync(taskId, ct, request.ExtractionRevision);
        var state = BookState.Read(binding);
        state.RequireNoPendingBatch();
        var rows = state.Rows(task);
        var selected = request.Items.Select(i =>
        {
            if (!rows.TryGetValue(i.SegmentId, out var row) || row.Segment.Version != i.Version || !Changed(row))
                throw new SpiderException("segment_version_conflict", 409);
            if (row.Paragraph.Issue is "conflict" or "source_changed" or "missing")
                throw new SpiderException("spider_conflict", 409);
            return row;
        }).ToArray();
        var batch = new RemoteBatch(Guid.NewGuid(), selected.Select(row => new SegmentUpdate(row.Chapter.ChapterId,
            row.Paragraph.Remote.ParagraphIndex, row.Paragraph.Remote.Version, Render(row.Segment))).ToArray());
        if (batch.Items.Any(i => i.TranslatedText.Trim() != i.TranslatedText))
            throw new SpiderException("spider_outer_whitespace");
        // 与 JsonContent.Create 使用相同的序列化设置，按发送字节数核对 Spider 的 JSON 限制。
        if (JsonSerializer.SerializeToUtf8Bytes(batch, JsonSerializerOptions.Web).Length > 8 * 1024 * 1024)
            throw new SpiderException("spider_batch_too_large", 413);
        // 请求一旦离开本机就可能已落库。先持久化原文版本、请求编号和实际发送内容。
        state.Pending = new(task.ExtractionRevision, batch, selected.Select(r => r.Segment.Id).ToArray(),
            selected.Select(r => r.Segment.TargetText!).ToArray());
        state.Store(binding);
        await db.SaveChangesAsync(ct);
        return await DeliverAsync(binding, task, state, selected, state.Pending, ct);
    }

    private async Task<SpiderChanges> DeliverAsync(SpiderBinding binding, TranslationTask task, BookState state,
        BookRow[] selected, OutgoingBatch pending, CancellationToken ct)
    {
        var batch = pending.Payload;
        SegmentReceipt receipt;
        try { receipt = await client.RequestAsync<SegmentReceipt>(binding, "/segments", ct, batch); }
        catch (SpiderException ex) when (ex.StatusCode == 413)
        {
            // 网关也可能设置更低的限制。已明确拒收的请求可以立即缩小范围重选。
            state.Pending = null;
            state.Store(binding);
            await db.SaveChangesAsync(ct);
            throw;
        }
        if (receipt.Results?.Length != batch.Items.Length) throw new SpiderException("spider_invalid_response", 502);
        var remote = await MaterialsAsync(binding, ct);
        var byPosition = remote.Chapters.SelectMany(ch => ch.Paragraphs.Select(p => (ch.ChapterId, Paragraph: p)))
            .ToDictionary(e => (e.ChapterId, e.Paragraph.ParagraphIndex), e => e.Paragraph);
        var results = new List<SpiderResult>();
        for (var index = 0; index < selected.Length; index++)
        {
            var row = selected[index];
            var item = batch.Items[index];
            var result = receipt.Results[index];
            if (result is null || result.Index != index || result.Status is not ("saved" or "conflict" or "missing" or "invalid")
                || result.Status != "invalid" && (result.ChapterId != item.ChapterId || result.ParagraphIndex != item.ParagraphIndex))
                throw new SpiderException("spider_invalid_response", 502);
            var status = result.Status;
            var current = byPosition.GetValueOrDefault((item.ChapterId, item.ParagraphIndex));
            if (status is "saved" or "conflict")
            {
                status = Compare(row, current);
                if (result.Status == "saved" && status == "conflict" && current!.TranslatedText == item.TranslatedText)
                {
                    row.Paragraph.Remote = current;
                    row.Paragraph.LastTarget = pending.LocalTargets[index];
                    status = "saved";
                }
            }
            row.Paragraph.Issue = status == "saved" ? null : status;
            row.Paragraph.Observed = status == "conflict" ? current : null;
            results.Add(new(row.Segment.Id, row.Segment.Order, status));
        }
        state.Pending = null;
        state.Results = results.ToArray();
        state.Store(binding);
        await db.SaveChangesAsync(ct);
        return Changes(state, task);
    }
}
