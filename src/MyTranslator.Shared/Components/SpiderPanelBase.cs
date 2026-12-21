using Microsoft.AspNetCore.Components;
using MyTranslator.Contracts;
using MyTranslator.Shared.Services;

namespace MyTranslator.Shared.Components;

/// <summary>面板由工作台按任务和修订创建，销毁时取消请求并丢弃晚到的结果。</summary>
public abstract class SpiderPanelBase : ComponentBase, IDisposable
{
    /// <summary>当前本地任务。</summary>
    [Parameter, EditorRequired] public Guid TaskId { get; set; }

    /// <summary>父工作台有未保存内容或活动运行时禁止提交。</summary>
    [Parameter] public bool Disabled { get; set; }

    [Inject] private MudBlazor.IDialogService Dialogs { get; set; } = null!;

    protected async Task<bool> ConfirmAsync(string title, string message)
    {
        var dialog = await Dialogs.ShowAsync<ConfirmDialog>(title, new MudBlazor.DialogParameters<ConfirmDialog>
        {
            { x => x.Title, title }, { x => x.Message, message }
        }, new MudBlazor.DialogOptions { NoHeader = true, CloseOnEscapeKey = true, BackdropClick = false });
        return IsConfirmed(await dialog.Result) && !Lifetime.IsCancellationRequested && !Disabled;
    }

    // 共享确认框的取消按钮返回 Ok(false)，只有明确的 true 才能执行操作。
    internal static bool IsConfirmed(MudBlazor.DialogResult? result) => result is { Canceled: false, Data: true };

    [Inject] private WorkbenchClient Client { get; set; } = null!;
    [Inject] private ApiErrorMessageProvider Errors { get; set; } = null!;

    private readonly CancellationTokenSource _lifetime = new();
    protected SpiderPanelBase() => Lifetime = _lifetime.Token;
    protected CancellationToken Lifetime { get; }
    protected bool Busy { get; private set; }
    protected string? Error { get; private set; }
    protected string? NextCursor { get; private set; }

    protected async Task<T> SendAsync<T>(string path, object? body = null)
    {
        var ct = Lifetime;
        ct.ThrowIfCancellationRequested();
        var result = await Client.RequestAsync<T>($"tasks/{TaskId}/spider/{path}", body, ct);
        ct.ThrowIfCancellationRequested();
        return result;
    }

    protected async Task<T[]> ReadPageAsync<T>(string path, T[]? previous = null)
    {
        var cursor = previous is null ? null : NextCursor;
        var separator = path.Contains('?') ? '&' : '?';
        var url = $"{path}{separator}limit=200" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor));
        var page = await SendAsync<SpiderPage<T>>(url);
        NextCursor = page.NextCursor;
        return previous is null ? page.Items : [.. previous, .. page.Items];
    }

    protected async Task<T?> FindRowAsync<T>(string path, Func<T, bool> match) where T : class
    {
        T[]? rows = null;
        do
        {
            rows = await ReadPageAsync(path, rows);
            if (rows.FirstOrDefault(match) is { } row) return row;
        } while (NextCursor is not null);
        return null;
    }

    protected void ClearError() => Error = null;

    protected async Task RunAsync(Func<Task> action, Func<bool>? isCurrent = null)
    {
        if (Busy || _lifetime.IsCancellationRequested) return;
        Busy = true;
        Error = null;
        try { await action(); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is ApiErrorException or HttpRequestException or OperationCanceledException)
        {
            if (!Lifetime.IsCancellationRequested && (isCurrent?.Invoke() ?? true)) Error = Errors.ForException(ex);
        }
        finally { Busy = false; }
    }

    public void Dispose()
    {
        _lifetime.Cancel();
        _lifetime.Dispose();
        GC.SuppressFinalize(this);
    }
}
