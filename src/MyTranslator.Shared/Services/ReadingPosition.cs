using System.Text.Json;
using Microsoft.JSInterop;

namespace MyTranslator.Shared.Services;

/// <summary>仅保存定位数字，不写入文件内容、检索词和草稿。</summary>
public sealed record ReadingPosition(Guid TaskId, int Revision, int Order, int Member, string? Status = null, string? Issue = null, string? Severity = null)
{
    public int? Restore(Guid task, int revision) =>
        TaskId == task && Revision == revision && Order > 0 ? Order : null;

    public async Task SaveAsync(IJSRuntime js)
    {
        await js.InvokeVoidAsync("mtStorage.setItem", $"mt.reading.{TaskId:N}", JsonSerializer.Serialize(this));
        await js.InvokeVoidAsync("mtStorage.setItem", "mt.lastTask", TaskId.ToString("N"));
    }

    public static async Task<ReadingPosition?> LoadAsync(IJSRuntime js, Guid? task = null)
    {
        var key = task?.ToString("N") ?? await js.InvokeAsync<string?>("mtStorage.getItem", "mt.lastTask");
        if (key is null) return null;
        var raw = await js.InvokeAsync<string?>("mtStorage.getItem", $"mt.reading.{key}");
        try { return raw is null ? null : JsonSerializer.Deserialize<ReadingPosition>(raw); }
        catch (JsonException) { return null; }
    }
}
