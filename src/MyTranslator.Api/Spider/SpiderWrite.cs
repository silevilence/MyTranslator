using Microsoft.EntityFrameworkCore;
using MyTranslator.Api.Data;
using MyTranslator.Api.FileTasks;
using MyTranslator.Api.Rules;
using MyTranslator.Contracts;

namespace MyTranslator.Api.Spider;

internal sealed record BookRow(BookChapter Chapter, BookParagraph Paragraph, TranslationSegment Segment);
internal sealed record SegmentUpdate(string ChapterId, int ParagraphIndex, string Version, string TranslatedText);
internal sealed record RemoteBatch(Guid RequestId, SegmentUpdate[] Items);
internal sealed record ReceiptItem(int Index, string Status, string? ChapterId, int? ParagraphIndex);
internal sealed record SegmentReceipt(ReceiptItem[] Results);

internal sealed partial class BookState
{
    public SpiderResult[] Results { get; set; } = [];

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
        var results = state.Results.ToDictionary(r => r.SegmentId);
        var items = state.Rows(task).Values.Where(Changed).Select(row =>
        {
            var status = results.GetValueOrDefault(row.Segment.Id)?.Status;
            return new SpiderChange(row.Segment.Id, row.Segment.Version, row.Chapter.Title, row.Chapter.ChapterId,
                row.Paragraph.Remote.ParagraphIndex, row.Segment.Order, Render(row.Segment),
                status is null or "saved" ? "ready" : status);
        }).ToArray();
        return new(task.ExtractionRevision, items, state.Results);
    }

    private static bool Changed(BookRow row) =>
        row.Segment.TargetText is not null && row.Segment.TargetText != row.Paragraph.LastTarget;

    private static string Render(TranslationSegment segment)
    {
        var context = new TranslationRuleContext(segment.Id, segment.SourceText, segment.TargetText, segment.MarkupTableJson, "markdown");
        if (new PlaceholderIntegrityRule().Evaluate(context) is not null)
            throw new SpiderException("placeholder_integrity_violation");
        try
        {
            return FileTaskService.RestoreMarkup(segment.TargetText!, segment.SourceText, segment.MarkupTableJson).Trim();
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
        var rows = state.Rows(task);
        var selected = request.Items.Select(i =>
        {
            if (!rows.TryGetValue(i.SegmentId, out var row) || row.Segment.Version != i.Version || !Changed(row))
                throw new SpiderException("segment_version_conflict", 409);
            return row;
        }).ToArray();
        var batch = new RemoteBatch(Guid.NewGuid(), selected.Select(row => new SegmentUpdate(row.Chapter.ChapterId,
            row.Paragraph.Remote.ParagraphIndex, row.Paragraph.Remote.Version, Render(row.Segment))).ToArray());
        return await DeliverAsync(binding, task, state, selected, batch, ct);
    }

    private async Task<SpiderChanges> DeliverAsync(SpiderBinding binding, TranslationTask task, BookState state,
        BookRow[] selected, RemoteBatch batch, CancellationToken ct)
    {
        var receipt = await client.RequestAsync<SegmentReceipt>(binding, "/segments", ct, batch);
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
            if (status == "saved")
            {
                var current = byPosition.GetValueOrDefault((item.ChapterId, item.ParagraphIndex));
                if (current is null) status = "missing";
                else if (current.SourceText != row.Paragraph.Remote.SourceText || current.TranslatedText != item.TranslatedText)
                    status = "conflict";
                else
                {
                    row.Paragraph.Remote = current;
                    row.Paragraph.LastTarget = row.Segment.TargetText;
                }
            }
            results.Add(new(row.Segment.Id, row.Segment.Order, status));
        }
        state.Results = results.ToArray();
        state.Store(binding);
        await db.SaveChangesAsync(ct);
        return Changes(state, task);
    }
}
