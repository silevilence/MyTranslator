using Microsoft.EntityFrameworkCore;
using MyTranslator.Api.Data;
using MyTranslator.Api.TaskOperations;
using MyTranslator.Contracts;

namespace MyTranslator.Api.Spider;

internal sealed partial class BookState
{
    public Dictionary<Guid, string> Published { get; set; } = [];
    public Dictionary<Guid, string[]> Publishing { get; set; } = [];
}

internal sealed partial class SpiderService
{
    private sealed record RemoteReview(string Id, string ChapterId, int[] ParagraphIndices, string Severity,
        string Suggestion, string? ReplacementText, string Resolution, string? ResolutionNote);
    private sealed record ReviewList(RemoteReview[] Reviews);
    private sealed record NewReview(RemoteReview Review);
    private sealed record ReviewReceipt(bool Ok);

    private async Task<RemoteReview[]> ReadReviewsAsync(SpiderBinding binding, CancellationToken ct)
    {
        var rows = (await client.RequestAsync<ReviewList>(binding, "/reviews", ct)).Reviews;
        if (rows is null || rows.Any(r => r is null || string.IsNullOrWhiteSpace(r.Id) || r.Id is "." or ".."
            || string.IsNullOrWhiteSpace(r.ChapterId) || r.ParagraphIndices is null || r.Suggestion is null)
            || rows.DistinctBy(r => r.Id).Count() != rows.Length)
            throw new SpiderException("spider_invalid_response", 502);
        return rows;
    }

    private static SpiderReview RemoteView(RemoteReview review, BookChapter? chapter) =>
        new(null, review.Id, review.ChapterId, chapter?.Title ?? review.ChapterId,
            review.ParagraphIndices, review.Severity, review.Suggestion, review.ReplacementText,
            review.Resolution, review.ResolutionNote, null,
            chapter is null || review.Resolution == "superseded" ||
            review.ParagraphIndices.Any(index => !chapter.Paragraphs.Any(p => p.Remote.ParagraphIndex == index)));

    private static SpiderReview LocalView(ReviewComment comment, BookRow row, bool stale) =>
        new(comment.Id, null, row.Chapter.ChapterId, row.Chapter.Title,
            [row.Paragraph.Remote.ParagraphIndex], comment.Severity.ToWireValue(),
            string.IsNullOrWhiteSpace(comment.Suggestion) ? comment.Issue : comment.Issue + "\n" + comment.Suggestion,
            null, "open", null, SegmentHistory.Decision(row.Segment, comment), stale);

    private async Task<SpiderReview[]> ReviewViewsAsync(SpiderBinding binding, TranslationTask task, BookState state, CancellationToken ct)
    {
        var chapters = state.Chapters.ToDictionary(c => c.ChapterId);
        var remote = (await ReadReviewsAsync(binding, ct)).ToDictionary(r => r.Id,
            r => RemoteView(r, chapters.GetValueOrDefault(r.ChapterId)));
        var rows = state.Rows(task);
        var views = new List<SpiderReview>();
        var comments = await (from comment in db.ReviewComments
            join segment in db.ReviewRunSegments on new { comment.RunId, comment.SegmentId }
                equals new { segment.RunId, segment.SegmentId }
            where comment.Segment.TaskId == task.Id
            orderby comment.Segment.Order, comment.Position
            select new { Comment = comment, segment.SegmentVersion, segment.TargetText }).ToListAsync(ct);
        foreach (var item in comments)
        {
            var comment = item.Comment;
            var row = rows[comment.SegmentId];
            var stale = SegmentHistory.ChangedSince(row.Segment, item.SegmentVersion, item.TargetText)
                || row.Paragraph.LastTarget != row.Segment.TargetText || row.Paragraph.Issue is not null;
            var local = LocalView(comment, row, stale);
            // 新增意见没有幂等键。仅匹配在本次提交之后出现的、位置与内容都相同的意见。
            if (state.Publishing.TryGetValue(comment.Id, out var previous))
            {
                var matches = remote.Values.Where(r => SameReview(local, r) && !previous.Contains(r.RemoteId)).Take(2).ToList();
                if (matches.Count > 1) local = local with { Stale = true };
                if (matches.Count == 1)
                {
                    state.Published[comment.Id] = matches[0].RemoteId!;
                    state.Publishing.Remove(comment.Id);
                }
            }
            if (state.Published.TryGetValue(comment.Id, out var remoteId) && remote.Remove(remoteId, out var linked))
                views.Add(linked with { LocalId = comment.Id, LocalDecision = local.LocalDecision, Stale = linked.Stale || stale });
            else views.Add(local);
        }
        foreach (var expired in state.ExpiredReviews)
        {
            if (state.Published.TryGetValue(expired.LocalId!.Value, out var id) && remote.Remove(id, out var linked))
                views.Add(linked with { LocalId = expired.LocalId, LocalDecision = expired.LocalDecision, Stale = true });
            else views.Add(expired);
        }
        return [.. views, .. remote.Values];
    }

    private static bool SameReview(SpiderReview local, SpiderReview remote) =>
        local.ChapterId == remote.ChapterId && local.ParagraphIndices.SequenceEqual(remote.ParagraphIndices)
        && local.Severity == remote.Severity && local.Suggestion == remote.Suggestion;

    public async Task<SpiderReview[]> ReviewsAsync(Guid taskId, CancellationToken ct)
    {
        await using var operation = Lock(taskId);
        var binding = await BindingAsync(taskId, ct);
        return await ReviewViewsAsync(binding, await LoadBookAsync(taskId, ct), BookState.Read(binding), ct);
    }

    public async Task<SpiderReview> PublishReviewAsync(Guid taskId, PublishReview request, CancellationToken ct)
    {
        await using var operation = Lock(taskId);
        var binding = await WritableAsync(taskId, ct);
        var task = await LoadBookAsync(taskId, ct, request.ExtractionRevision);
        var state = BookState.Read(binding);
        var reviews = await ReviewViewsAsync(binding, task, state, ct);
        var item = reviews.SingleOrDefault(r => r.LocalId == request.LocalId) ?? throw new SpiderException("spider_not_found", 404);
        if (item.RemoteId is not null)
        {
            state.Store(binding);
            await db.SaveChangesAsync(ct);
            return item;
        }
        if (item.Stale) throw new SpiderException("spider_conflict", 409);
        var chapter = state.Chapters.Single(c => c.ChapterId == item.ChapterId);
        var local = chapter.Paragraphs.Single(p => p.Remote.ParagraphIndex == item.ParagraphIndices.Single()).Remote;
        var remote = (await MaterialsAsync(binding, ct, item.ChapterId)).Chapters
            .SingleOrDefault(c => c.ChapterId == item.ChapterId)?.Paragraphs.SingleOrDefault(p => p.ParagraphIndex == local.ParagraphIndex);
        if (remote is null || remote.SourceText != local.SourceText || remote.TranslatedText != local.TranslatedText)
            throw new SpiderException("spider_conflict", 409);

        state.Publishing[request.LocalId] = reviews.Where(r => r.RemoteId is not null && SameReview(item, r))
            .Select(r => r.RemoteId!).ToArray();
        state.Store(binding);
        await db.SaveChangesAsync(ct);
        var created = (await client.RequestAsync<NewReview>(binding, "/reviews", ct,
            new { item.ChapterId, item.ParagraphIndices, item.Severity, item.Suggestion })).Review;
        if (created is null || string.IsNullOrWhiteSpace(created.Id) || created.ParagraphIndices is null ||
            !SameReview(item, RemoteView(created, chapter))) throw new SpiderException("spider_invalid_response", 502);
        state.Published[request.LocalId] = created.Id;
        state.Publishing.Remove(request.LocalId);
        state.Store(binding);
        await db.SaveChangesAsync(ct);
        return item with { RemoteId = created.Id };
    }

    public async Task<SpiderReview> ResolveReviewAsync(Guid taskId, ResolveReview request, CancellationToken ct)
    {
        if (request.Resolution is not ("open" or "accepted" or "partially_accepted" or "rejected" or "resolved" or "ignored"))
            throw new SpiderException("spider_invalid_data");
        await using var operation = Lock(taskId);
        var binding = await WritableAsync(taskId, ct);
        var task = await LoadBookAsync(taskId, ct, request.ExtractionRevision);
        var state = BookState.Read(binding);
        async Task<SpiderReview> ReadAsync() =>
            (await ReviewViewsAsync(binding, task, state, ct)).SingleOrDefault(r => r.RemoteId == request.RemoteId)
                ?? throw new SpiderException("spider_not_found", 404);
        var review = await ReadAsync();
        if (review.Resolution == "superseded" || review.Resolution != request.Previous || review.ResolutionNote != request.PreviousNote)
            throw new SpiderException("spider_conflict", 409);
        var receipt = await client.RequestAsync<ReviewReceipt>(binding, "/reviews/" + Uri.EscapeDataString(request.RemoteId),
            ct, new { request.Resolution, resolutionNote = request.Note }, HttpMethod.Put);
        if (!receipt.Ok) throw new SpiderException("spider_invalid_response", 502);
        var updated = await ReadAsync();
        if (updated.Resolution != request.Resolution) throw new SpiderException("spider_conflict", 409);
        return updated;
    }
}
