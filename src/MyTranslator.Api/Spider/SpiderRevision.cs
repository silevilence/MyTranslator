using Microsoft.EntityFrameworkCore;
using MyTranslator.Api.Data;
using MyTranslator.Api.FileTasks;
using MyTranslator.Api.TaskOperations;
using MyTranslator.Contracts;

namespace MyTranslator.Api.Spider;

internal sealed partial class BookState
{
    public List<SpiderArchivedText> Archive { get; init; } = [];
    public List<SpiderReview> ExpiredReviews { get; init; } = [];
}

internal sealed partial class SpiderService
{
    public async Task<SpiderArchivedText[]> ArchiveAsync(Guid id, CancellationToken ct) =>
        BookState.Read(await BindingAsync(id, ct)).Archive.ToArray();

    private static SpiderParagraphChange[] ParagraphChanges(TranslationTask task, BookState state,
        RemoteMaterials materials, List<SpiderChapterChange> changes)
    {
        var affected = changes.Where(c => c.Changed || c.NewOrder is null).Select(c => c.ChapterId).ToHashSet();
        if (affected.Count == 0) return [];
        var current = materials.Chapters.ToDictionary(c => c.ChapterId);
        var segments = task.Segments.ToDictionary(s => s.Id);
        var result = new List<SpiderParagraphChange>();
        foreach (var chapter in state.Chapters.Where(c => affected.Contains(c.ChapterId)))
        {
            var updated = current.GetValueOrDefault(chapter.ChapterId)?.Paragraphs ?? [];
            var matches = ParagraphAlignment.Match(chapter.Paragraphs, updated);
            var reused = matches.Values.ToHashSet();
            foreach (var paragraph in chapter.Paragraphs)
            {
                var index = paragraph.Remote.ParagraphIndex;
                var row = paragraph.SegmentId is { } id ? segments[id] : null;
                result.Add(new(chapter.ChapterId, chapter.Title, index, matches.TryGetValue(index, out var next) ? next : null,
                    paragraph.Remote.SourceText, ArchiveText(row), row?.ConfirmationStatus == SegmentConfirmationStatus.Confirmed));
            }
            foreach (var added in updated.Where(p => !reused.Contains(p.ParagraphIndex)))
                result.Add(new(chapter.ChapterId, chapter.Title, null, added.ParagraphIndex, added.SourceText, added.TranslatedText, false));
        }
        return result.ToArray();
    }

    private static string? ArchiveText(TranslationSegment? row)
    {
        if (row?.TargetText is null) return null;
        try { return FileTaskService.RestoreMarkup(row.TargetText, row.SourceText, row.MarkupTableJson); }
        catch (InvalidFileTaskRequestException) { return row.TargetText; } // 无法还原标记也要保留用户原稿。
    }

    private async Task ReviseAsync(TranslationTask task, BookState state, RemoteMaterials materials,
        SpiderSourcePreview preview, CancellationToken ct)
    {
        var affected = preview.Chapters.Where(c => c.Changed || c.NewOrder is null).Select(c => c.ChapterId).ToHashSet();
        var rows = state.Rows(task);
        var comments = await db.ReviewComments.Where(c => c.Segment.TaskId == task.Id).ToListAsync(ct);
        foreach (var comment in comments)
        {
            var row = rows[comment.SegmentId];
            if (!affected.Contains(row.Chapter.ChapterId)) continue;
            state.ExpiredReviews.Add(LocalView(comment, row, true));
            db.ReviewComments.Remove(comment);
        }
        foreach (var p in preview.Paragraphs)
            if (p.OldIndex is { } index && p.NewIndex is null && p.TranslatedText is not null)
                state.Archive.Add(new(task.ExtractionRevision, p.ChapterId, p.Chapter, index, p.SourceText, p.TranslatedText, p.Confirmed));

        var previous = state.Chapters.ToDictionary(c => c.ChapterId);
        var matches = preview.Paragraphs.Where(p => p.NewIndex.HasValue && p.OldIndex.HasValue)
            .ToDictionary(p => (p.ChapterId, p.NewIndex!.Value), p => p.OldIndex!.Value);
        state.Chapters.Clear();
        foreach (var chapter in materials.Chapters)
        {
            if (!previous.TryGetValue(chapter.ChapterId, out var old))
            {
                state.Chapters.Add(NewChapter(chapter));
                continue;
            }
            if (!affected.Contains(chapter.ChapterId))
            {
                state.Chapters.Add(old);
                continue;
            }
            var updated = new BookChapter { Id = old.Id, ChapterId = old.ChapterId, Title = chapter.Title };
            var byIndex = old.Paragraphs.ToDictionary(p => p.Remote.ParagraphIndex);
            foreach (var remote in chapter.Paragraphs)
            {
                if (!matches.TryGetValue((chapter.ChapterId, remote.ParagraphIndex), out var index))
                {
                    updated.Paragraphs.Add(new() { Remote = remote });
                    continue;
                }
                var paragraph = byIndex[index];
                if (paragraph.SegmentId is { } id) Rebase(rows[id], remote);
                paragraph.Remote = remote;
                updated.Paragraphs.Add(paragraph);
            }
            state.Chapters.Add(updated);
        }
    }

    private static void Rebase(BookRow row, RemoteParagraph remote)
    {
        var segment = row.Segment;
        var paragraph = row.Paragraph;
        SegmentHistory.Record(segment, "source_revision");
        segment.Version++;
        if (paragraph.Issue == "conflict" && paragraph.Remote.TranslatedText == remote.TranslatedText)
        {
            paragraph.Observed = remote;
            return;
        }
        paragraph.Issue = null;
        paragraph.Observed = null;
        if (paragraph.Remote.TranslatedText == remote.TranslatedText) return;
        var target = SpiderLayout.ReadTarget(remote.TranslatedText, segment.MarkupTableJson);
        if (segment.TargetText is null && paragraph.LastTarget is null && target is not null)
        {
            segment.TargetText = target;
            segment.ConfirmationStatus = SegmentConfirmationStatus.Translated;
        }
        else if (segment.TargetText != target && segment.TargetText is not null)
        {
            paragraph.Issue = "conflict";
            paragraph.Observed = remote;
        }
        paragraph.LastTarget = target;
    }
}
