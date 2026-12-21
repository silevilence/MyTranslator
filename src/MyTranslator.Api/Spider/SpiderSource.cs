using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MyTranslator.Api.Data;
using MyTranslator.Api.FileTasks;
using MyTranslator.Contracts;

namespace MyTranslator.Api.Spider;

internal sealed partial class SpiderService
{
    public async Task<SpiderSourcePreview> SourceAsync(Guid taskId, CancellationToken ct)
    {
        await using var operation = Lock(taskId);
        var binding = await BindingAsync(taskId, ct);
        return PreviewSource(await LoadBookAsync(taskId, ct), BookState.Read(binding), await MaterialsAsync(binding, ct));
    }

    private static SpiderSourcePreview PreviewSource(TranslationTask task, BookState state, RemoteMaterials materials)
    {
        var old = state.Chapters.Select((chapter, i) => (chapter, order: i + 1)).ToDictionary(x => x.chapter.ChapterId);
        var current = materials.Chapters.Select(c => c.ChapterId).ToHashSet();
        var changes = new List<SpiderChapterChange>();
        var previousOrder = 0;
        var reordered = false;
        var order = 0;
        foreach (var chapter in materials.Chapters)
        {
            order++;
            if (!old.TryGetValue(chapter.ChapterId, out var entry))
            {
                changes.Add(new(chapter.ChapterId, chapter.Title, null, order, false, chapter.Paragraphs.Length));
                continue;
            }
            if (entry.order < previousOrder) reordered = true;
            previousOrder = entry.order;
            var changed = chapter.Title != entry.chapter.Title ||
                !entry.chapter.Paragraphs.Select(p => SourceKey(p.Remote)).SequenceEqual(chapter.Paragraphs.Select(SourceKey));
            if (changed || entry.order != order)
                changes.Add(new(chapter.ChapterId, chapter.Title, entry.order, order, changed, chapter.Paragraphs.Length));
        }
        foreach (var (chapter, index) in old.Values.Where(e => !current.Contains(e.chapter.ChapterId)))
            changes.Add(new(chapter.ChapterId, chapter.Title, index, null, false, chapter.Paragraphs.Count));

        var bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            task.Id, task.ExtractionRevision, materials.Chapters,
            segments = task.Segments.OrderBy(s => s.Order).Select(s => new { s.Id, s.Version })
        });
        return new(task.ExtractionRevision, Convert.ToHexString(SHA256.HashData(bytes)), changes.ToArray(), reordered,
            ParagraphChanges(task, state, materials, changes));

        static (int, string, bool) SourceKey(RemoteParagraph p) => (p.ParagraphIndex, p.SourceText, p.Status == "skipped");
    }

    public async Task<FileTaskSummary> ApplySourceAsync(Guid taskId, SpiderSourceUpdate request, CancellationToken ct)
    {
        await using var operation = Lock(taskId);
        var binding = await WritableAsync(taskId, ct);
        var task = await LoadBookAsync(taskId, ct, request.ExtractionRevision);
        var state = BookState.Read(binding);
        state.RequireNoPendingBatch();
        var materials = await MaterialsAsync(binding, ct);
        var preview = PreviewSource(task, state, materials);
        if (request.Version != preview.Version) throw new SpiderException("spider_conflict", 409);
        if (request.Mode == "revise" && request.ChapterIds is { Length: 0 } &&
            preview.Chapters.Any(c => c.Changed || c.NewOrder is null))
        {
            await ReviseAsync(task, state, materials, preview, ct);
            return await ApplyLayoutAsync(task, binding, state, ct);
        }
        if (request.Mode != "append" || request.ChapterIds is null)
            throw new SpiderException("spider_invalid_data");
        var selected = request.ChapterIds.ToHashSet();
        var candidates = preview.Chapters.Where(c => c.OldOrder is null).Select(c => c.ChapterId);
        if (selected.Count != request.ChapterIds.Length || !selected.IsSubsetOf(candidates)
            || selected.Count == 0 && !preview.Reordered)
            throw new SpiderException("spider_invalid_data");

        var existing = state.Chapters.ToDictionary(c => c.ChapterId);
        var ordered = new List<BookChapter>();
        foreach (var chapter in materials.Chapters)
        {
            if (existing.Remove(chapter.ChapterId, out var previous)) ordered.Add(previous);
            else if (selected.Contains(chapter.ChapterId)) ordered.Add(NewChapter(chapter));
        }
        ordered.AddRange(state.Chapters.Where(c => existing.ContainsKey(c.ChapterId)));
        state.Chapters.Clear();
        state.Chapters.AddRange(ordered);
        return await ApplyLayoutAsync(task, binding, state, ct);
    }

    private async Task<FileTaskSummary> ApplyLayoutAsync(TranslationTask task, SpiderBinding binding, BookState state, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // 先把旧序号移到负数区间，交换两章时也不会碰撞 (TaskId, Order) 唯一索引。
        var previous = task.Segments.Select(s => s.Id).ToHashSet();
        foreach (var segment in task.Segments) segment.Order = -segment.Order;
        await db.SaveChangesAsync(ct);
        await db.ProtectedBlocks.Where(b => b.TaskId == task.Id).ExecuteDeleteAsync(ct);
        SpiderLayout.Build(task, state);
        db.TranslationSegments.AddRange(task.Segments.Where(s => !previous.Contains(s.Id)));
        db.ProtectedBlocks.AddRange(task.ProtectedBlocks);
        task.ExtractionRevision++;
        task.WorkPositionJson = null;
        task.LastActivityAt = DateTimeOffset.UtcNow;
        state.Results = [];
        state.Store(binding);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return FileTaskService.ToSummary(task);
    }
}
