using Microsoft.EntityFrameworkCore;
using MyTranslator.Api.Data;
using MyTranslator.Api.TaskOperations;
using MyTranslator.Contracts;

namespace MyTranslator.Api.Spider;

internal sealed record ConnectionRequest(string ServiceUrl, string Token);
internal sealed record CredentialRequest(string Token);

internal sealed partial class SpiderService(AppDbContext db, SpiderClient client, TaskOperationLock taskLock)
{
    public async Task<SpiderPreview> PreviewAsync(ConnectionRequest request, CancellationToken ct)
    {
        var origin = client.Origin(request.ServiceUrl);
        var task = await client.VerifyAsync(origin, request.Token, ct);
        var localId = await db.SpiderBindings.Where(b => b.ServiceUrl == origin && b.RemoteId == task.Id)
            .Select(b => (Guid?)b.TaskId).SingleOrDefaultAsync(ct);
        return new(origin, task.Id, task.Name, task.SourceLang, task.TargetLang, task.Progress.Total,
            task.Progress.Completed, task.Progress.Failed, localId);
    }

    public async Task<SpiderPreview> RenewAsync(Guid taskId, CredentialRequest request, CancellationToken ct)
    {
        await using var operation = Lock(taskId);
        var binding = await WritableAsync(taskId, ct);
        var preview = await PreviewAsync(new(binding.ServiceUrl, request.Token), ct);
        if (preview.LocalTaskId != taskId) throw new SpiderException("spider_forbidden", 403);
        client.SetCredential(binding, request.Token);
        await db.SaveChangesAsync(ct);
        return preview;
    }

    private IAsyncDisposable Lock(Guid taskId) =>
        taskLock.TryAcquire(taskId) ?? throw new SpiderException("task_busy", 409);

    private async Task<SpiderBinding> WritableAsync(Guid taskId, CancellationToken ct)
    {
        var binding = await BindingAsync(taskId, ct);
        if (await db.TranslationRuns.AnyAsync(r => r.ActiveTaskLockId == taskId, ct)
            || await db.ReviewRuns.AnyAsync(r => r.ActiveTaskLockId == taskId, ct)
            || await db.TranslationTasks.AnyAsync(t => t.Id == taskId && t.Status == TranslationTaskStatus.Processing, ct))
            throw new SpiderException("task_busy", 409);
        return binding;
    }

    private async Task<SpiderBinding> BindingAsync(Guid taskId, CancellationToken ct) =>
        await db.SpiderBindings.SingleOrDefaultAsync(b => b.TaskId == taskId, ct)
            ?? throw new SpiderException("spider_not_found", 404);
}
