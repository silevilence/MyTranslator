using System.Security.Cryptography;
using System.Text.Json;
using MyTranslator.Api.Pagination;
using MyTranslator.Contracts;

namespace MyTranslator.Api.Spider;

internal static class SpiderEndpoints
{
    private sealed record PageCursor(string Snapshot, int Offset);

    private static async Task<SpiderPage<T>> PageAsync<T>(Guid taskId, string resource, string? cursor,
        string? limit, Func<Task<T[]>> read)
    {
        if (!int.TryParse(limit ?? "100", out var size) || size is < 1 or > 200)
            throw new SpiderException("invalid_pagination", 400);
        PageCursor? position = null;
        try { if (cursor is not null) position = OpaqueCursorCodec.Decode<PageCursor>(cursor); }
        catch (OpaqueCursorCodecException) { throw new SpiderException("invalid_cursor", 400); }
        var items = await read();
        if (cursor is null && items.Length <= size) return new(items, null);
        var snapshot = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { taskId, resource, items })));
        if (position is not null && (position.Snapshot != snapshot || position.Offset < 1 || position.Offset >= items.Length))
            throw new SpiderException("invalid_cursor", 400);
        var start = position?.Offset ?? 0;
        var end = Math.Min(items.Length, start + size);
        return new(items[start..end], end == items.Length ? null : OpaqueCursorCodec.Encode(new PageCursor(snapshot, end)));
    }

    public static void MapSpiderEndpoints(this WebApplication app)
    {
        app.MapPost("/api/spider/preview", (ConnectionRequest request, SpiderService service, CancellationToken ct) =>
            service.PreviewAsync(request, ct)).WithTags("Spider");
        app.MapPost("/api/tasks/imports/spider", (SpiderImportRequest request, SpiderService service, CancellationToken ct) =>
            service.ImportAsync(request, ct)).WithTags("Spider");

        var tasks = app.MapGroup("/api/tasks/{taskId:guid}/spider").WithTags("Spider");
        tasks.MapGet("/archive", (Guid taskId, string? cursor, string? limit, SpiderService service, CancellationToken ct) =>
            PageAsync(taskId, "archive", cursor, limit, () => service.ArchiveAsync(taskId, ct)));
        tasks.MapGet("/source", (Guid taskId, SpiderService service, CancellationToken ct) =>
            service.SourceAsync(taskId, ct));
        tasks.MapPost("/source", (Guid taskId, SpiderSourceUpdate request, SpiderService service, CancellationToken ct) =>
            service.ApplySourceAsync(taskId, request, ct));
        tasks.MapGet("/reviews", (Guid taskId, string? cursor, string? limit, SpiderService service, CancellationToken ct) =>
            PageAsync(taskId, "reviews", cursor, limit, () => service.ReviewsAsync(taskId, ct)));
        tasks.MapPost("/reviews", (Guid taskId, PublishReview request, SpiderService service, CancellationToken ct) =>
            service.PublishReviewAsync(taskId, request, ct));
        tasks.MapPost("/review-resolution", (Guid taskId, ResolveReview request, SpiderService service, CancellationToken ct) =>
            service.ResolveReviewAsync(taskId, request, ct));
        tasks.MapGet("/completion", (Guid taskId, SpiderService service, CancellationToken ct) =>
            service.CompletionAsync(taskId, ct));
        tasks.MapGet("/titles", (Guid taskId, string? cursor, string? limit, SpiderService service, CancellationToken ct) =>
            PageAsync(taskId, "titles", cursor, limit, () => service.TitlesAsync(taskId, ct)));
        tasks.MapPost("/titles", (Guid taskId, SpiderTitleUpdate request, SpiderService service, CancellationToken ct) =>
            service.SubmitTitleAsync(taskId, request, ct));
        tasks.MapGet("/changes", (Guid taskId, SpiderService service, CancellationToken ct) =>
            service.ChangesAsync(taskId, ct));
        tasks.MapPost("/segments", (Guid taskId, SpiderSubmit request, SpiderService service, CancellationToken ct) =>
            service.SubmitAsync(taskId, request, ct));
        tasks.MapPost("/retry", (Guid taskId, SpiderRetry request, SpiderService service, CancellationToken ct) =>
            service.RetryAsync(taskId, request, ct));
        tasks.MapPost("/resolve", (Guid taskId, SpiderResolution request, SpiderService service, CancellationToken ct) =>
            service.ResolveAsync(taskId, request, ct));
        tasks.MapGet("/terms", (Guid taskId, bool? live, string? cursor, string? limit, SpiderService service, CancellationToken ct) =>
            PageAsync(taskId, live == true ? "terms-live" : "terms", cursor, limit, () => service.TermsAsync(taskId, live == true, ct)));
        tasks.MapPost("/term-translations", (Guid taskId, SpiderTermBatch request, SpiderService service, CancellationToken ct) =>
            service.SubmitTermsAsync(taskId, request, ct));
        tasks.MapPost("/term-check", (Guid taskId, SpiderTermCheck request, SpiderService service, CancellationToken ct) =>
            service.CheckTermsAsync(taskId, request, ct));
        tasks.MapPost("/credentials", (Guid taskId, CredentialRequest request, SpiderService service, CancellationToken ct) =>
            service.RenewAsync(taskId, request, ct));
    }
}
