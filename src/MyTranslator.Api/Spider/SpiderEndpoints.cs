using MyTranslator.Contracts;

namespace MyTranslator.Api.Spider;

internal static class SpiderEndpoints
{
    public static void MapSpiderEndpoints(this WebApplication app)
    {
        app.MapPost("/api/spider/preview", (ConnectionRequest request, SpiderService service, CancellationToken ct) =>
            service.PreviewAsync(request, ct)).WithTags("Spider");
        app.MapPost("/api/tasks/imports/spider", (SpiderImportRequest request, SpiderService service, CancellationToken ct) =>
            service.ImportAsync(request, ct)).WithTags("Spider");

        var tasks = app.MapGroup("/api/tasks/{taskId:guid}/spider").WithTags("Spider");
        tasks.MapGet("/archive", (Guid taskId, SpiderService service, CancellationToken ct) =>
            service.ArchiveAsync(taskId, ct));
        tasks.MapGet("/source", (Guid taskId, SpiderService service, CancellationToken ct) =>
            service.SourceAsync(taskId, ct));
        tasks.MapPost("/source", (Guid taskId, SpiderSourceUpdate request, SpiderService service, CancellationToken ct) =>
            service.ApplySourceAsync(taskId, request, ct));
        tasks.MapGet("/reviews", (Guid taskId, SpiderService service, CancellationToken ct) =>
            service.ReviewsAsync(taskId, ct));
        tasks.MapPost("/reviews", (Guid taskId, PublishReview request, SpiderService service, CancellationToken ct) =>
            service.PublishReviewAsync(taskId, request, ct));
        tasks.MapPost("/review-resolution", (Guid taskId, ResolveReview request, SpiderService service, CancellationToken ct) =>
            service.ResolveReviewAsync(taskId, request, ct));
        tasks.MapGet("/completion", (Guid taskId, SpiderService service, CancellationToken ct) =>
            service.CompletionAsync(taskId, ct));
        tasks.MapGet("/titles", (Guid taskId, SpiderService service, CancellationToken ct) =>
            service.TitlesAsync(taskId, ct));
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
        tasks.MapGet("/terms", (Guid taskId, bool? live, SpiderService service, CancellationToken ct) =>
            service.TermsAsync(taskId, live == true, ct));
        tasks.MapPost("/term-translations", (Guid taskId, SpiderTermBatch request, SpiderService service, CancellationToken ct) =>
            service.SubmitTermsAsync(taskId, request, ct));
        tasks.MapPost("/term-check", (Guid taskId, SpiderTermCheck request, SpiderService service, CancellationToken ct) =>
            service.CheckTermsAsync(taskId, request, ct));
        tasks.MapPost("/credentials", (Guid taskId, CredentialRequest request, SpiderService service, CancellationToken ct) =>
            service.RenewAsync(taskId, request, ct));
    }
}
