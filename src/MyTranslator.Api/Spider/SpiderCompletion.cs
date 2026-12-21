using MyTranslator.Contracts;

namespace MyTranslator.Api.Spider;

internal sealed partial class SpiderService
{
    private sealed record RemoteCompletion(bool Complete, string[] Issues);

    public async Task<SpiderCompletion> CompletionAsync(Guid taskId, CancellationToken ct)
    {
        var binding = await BindingAsync(taskId, ct);
        var remote = await client.RequestAsync<RemoteCompletion>(binding, "/completion", ct);
        if (remote.Issues is null || remote.Complete != (remote.Issues.Length == 0))
            throw new SpiderException("spider_invalid_response", 502);

        await using var operation = Lock(taskId);
        await db.Entry(binding).ReloadAsync(ct);
        var state = BookState.Read(binding);
        var task = await LoadBookAsync(taskId, ct);
        var unsynced = state.Rows(task).Values.Count(row =>
            row.Segment.TargetText != row.Paragraph.LastTarget || row.Paragraph.Issue is not null);
        return new(DateTimeOffset.UtcNow, task.Segments.Count(s => s.TargetText is not null),
            task.Segments.Count, unsynced, state.Pending?.SegmentIds.Length ?? 0, remote.Complete, remote.Issues);
    }
}
