using Microsoft.AspNetCore.Components;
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
        }, new MudBlazor.DialogOptions { CloseOnEscapeKey = true, BackdropClick = false });
        return await dialog.Result is { Canceled: false } && !_lifetime.IsCancellationRequested && !Disabled;
    }

    [Inject] private WorkbenchClient Client { get; set; } = null!;
    [Inject] private ApiErrorMessageProvider Errors { get; set; } = null!;

    private readonly CancellationTokenSource _lifetime = new();
    protected CancellationToken Lifetime => _lifetime.Token;
    protected bool Busy { get; private set; }
    protected string? Error { get; private set; }

    protected async Task<T> SendAsync<T>(string path, object? body = null)
    {
        var ct = _lifetime.Token;
        var result = await Client.RequestAsync<T>($"tasks/{TaskId}/spider/{path}", body, ct);
        ct.ThrowIfCancellationRequested();
        return result;
    }

    protected async Task RunAsync(Func<Task> action)
    {
        if (Busy || _lifetime.IsCancellationRequested) return;
        Busy = true;
        Error = null;
        try { await action(); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is ApiErrorException or HttpRequestException or OperationCanceledException)
        {
            Error = Errors.ForException(ex);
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
