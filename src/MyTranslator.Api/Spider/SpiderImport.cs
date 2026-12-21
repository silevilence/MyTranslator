using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MyTranslator.Api.Data;
using MyTranslator.Api.FileTasks;
using MyTranslator.Api.Translation;

namespace MyTranslator.Api.Spider;

internal sealed record SpiderImportRequest(string ServiceUrl, string Token, string RemoteId);

internal sealed partial class SpiderService
{
    public async Task<FileTaskSummary> ImportAsync(SpiderImportRequest request, CancellationToken ct)
    {
        var preview = await PreviewAsync(new(request.ServiceUrl, request.Token), ct);
        if (preview.RemoteId != request.RemoteId) throw new SpiderException("spider_forbidden", 403);
        if (preview.LocalTaskId.HasValue) throw new SpiderException("spider_already_imported", 409);
        if (!Bcp47LanguageTag.TryNormalize(preview.SourceLanguage, out var source)
            || !Bcp47LanguageTag.TryNormalize(preview.TargetLanguage, out var target)
            || source.Equals(target, StringComparison.OrdinalIgnoreCase))
            throw new SpiderException("invalid_language_tag", 400);

        var task = new TranslationTask
        {
            Id = Guid.NewGuid(), SourceKind = "spider", FileType = "markdown",
            SourceLanguage = source, TargetLanguage = target, CreatedAt = DateTimeOffset.UtcNow,
            FileName = preview.Name.Replace('/', '-').Replace('\\', '-') + ".md",
            MediaType = "text/markdown", OriginalEncoding = "utf-8", GlossaryId = null
        };
        var binding = new SpiderBinding { TaskId = task.Id, RemoteId = preview.RemoteId, ServiceUrl = preview.ServiceUrl };
        client.SetCredential(binding, request.Token);
        var materials = await MaterialsAsync(binding, ct);
        var state = new BookState();
        foreach (var chapter in materials.Chapters)
            state.Chapters.Add(NewChapter(chapter));
        SpiderLayout.Build(task, state);
        await ImportGlossaryAsync(task, binding, state, ct);
        state.Store(binding);
        db.TranslationTasks.Add(task);
        db.SpiderBindings.Add(binding);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is SqliteException { SqliteExtendedErrorCode: 2067 }
            && ex.InnerException.Message.Contains("SpiderBindings.ServiceUrl", StringComparison.Ordinal))
        {
            throw new SpiderException("spider_already_imported", 409);
        }
        return FileTaskService.ToSummary(task);
    }

    private static BookChapter NewChapter(RemoteChapter chapter) => new()
    {
        ChapterId = chapter.ChapterId, Title = chapter.Title,
        Paragraphs = chapter.Paragraphs.Select(p => new BookParagraph { Remote = p }).ToList()
    };

    private async Task<RemoteMaterials> MaterialsAsync(SpiderBinding binding, CancellationToken ct, string? chapterId = null)
    {
        var path = "/materials" + (chapterId is null ? "" : "?chapterId=" + Uri.EscapeDataString(chapterId));
        var materials = await client.RequestAsync<RemoteMaterials>(binding, path, ct);
        var ids = new HashSet<string>();
        if (materials.Chapters is null || materials.Volumes is null || materials.Metadata is null)
            throw new SpiderException("spider_invalid_response", 502);
        foreach (var chapter in materials.Chapters)
        {
            if (chapter is null || string.IsNullOrWhiteSpace(chapter.ChapterId) || !ids.Add(chapter.ChapterId)
                || chapter.Paragraphs is null || chapter.Title is null)
                throw new SpiderException("spider_invalid_data");
            var indices = new HashSet<int>();
            foreach (var p in chapter.Paragraphs)
                if (p is null || p.ParagraphIndex < 0 || !indices.Add(p.ParagraphIndex)
                    || string.IsNullOrWhiteSpace(p.SourceText) || string.IsNullOrWhiteSpace(p.Version)
                    || p.Status is not ("pending" or "failed" or "translated" or "skipped"))
                    throw new SpiderException("spider_invalid_data");
        }
        return materials;
    }
}

/// <summary>把章节快照投影为工作台使用的分段、受保护块和正文下载模板。</summary>
internal static class SpiderLayout
{
    public static void Build(TranslationTask task, BookState state)
    {
        var existing = task.Segments.ToDictionary(s => s.Id);
        task.Segments.Clear();
        var template = new StringBuilder();
        var source = new StringBuilder();
        var order = 0;
        var unit = 0;
        var chapterOrder = 0;
        foreach (var chapter in state.Chapters)
        {
            var chapterJson = JsonSerializer.Serialize(new
            {
                id = chapter.Id, order = ++chapterOrder, title = chapter.Title, role = "content",
                resourcePath = chapter.ChapterId
            });
            var heading = "# " + chapter.Title + "\n\n";
            source.Append(heading);
            FileTaskService.AppendUnits(task, [ExtractedUnit.Protected(heading, "chapterTitle")],
                template, ref order, ref unit, chapterJson, "utf-8");
            foreach (var paragraph in chapter.Paragraphs)
            {
                var remote = paragraph.Remote;
                source.Append(remote.SourceText).Append("\n\n");
                if (paragraph.SegmentId is { } id)
                {
                    // 调序只改变分段的位置，保留版本、历史、审核意见与确认状态。
                    var original = existing[id];
                    original.Order = ++order;
                    original.SourceUnitOrder = ++unit;
                    original.ChapterJson = chapterJson;
                    template.Append(original.TemplateToken);
                    task.Segments.Add(original);
                    FileTaskService.AppendUnits(task, [ExtractedUnit.Protected("\n\n")],
                        template, ref order, ref unit, chapterJson, "utf-8");
                    continue;
                }
                var part = remote.Status == "skipped" ? ExtractedUnit.Protected(remote.SourceText, "skipped")
                    : MarkdownExtraction.ExtractParagraph(remote.SourceText);
                FileTaskService.AppendUnits(task, [part, ExtractedUnit.Protected("\n\n")],
                    template, ref order, ref unit, chapterJson, "utf-8");
                if (!part.IsSegment) continue;
                var segment = task.Segments[^1];
                segment.TargetText = ReadTarget(remote.TranslatedText, segment.MarkupTableJson);
                if (segment.TargetText is not null) segment.ConfirmationStatus = SegmentConfirmationStatus.Translated;
                paragraph.SegmentId = segment.Id;
                paragraph.LastTarget = segment.TargetText;
            }
        }
        if (order == 0) throw new SpiderException("spider_invalid_data");
        task.ChapterCount = chapterOrder;
        task.ProtectedBlockCount = task.ProtectedBlocks.Count;
        task.SourceBytes = Encoding.UTF8.GetBytes(source.ToString());
        task.ByteLength = task.SourceBytes.LongLength;
        task.ReconstructionTemplate = template.ToString();
        task.Status = task.Segments.All(s => s.TargetText != null) ? TranslationTaskStatus.Completed : TranslationTaskStatus.Created;
    }

    public static string? ReadTarget(string? target, string markup)
    {
        if (string.IsNullOrWhiteSpace(target)) return null;
        if (markup == "[]") return target;
        var extracted = MarkdownExtraction.ExtractParagraph(target);
        return extracted.IsSegment && extracted.MarkupTableJson == markup ? extracted.Text : target;
    }
}
