using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;
using MyTranslator.Shared.Services;

namespace MyTranslator.Shared.Components;

public abstract class SpiderEditBase : SpiderPanelBase
{
    [CascadingParameter] protected IMudDialogInstance Dialog { get; set; } = null!;
    [Inject] private AuthStateProvider Auth { get; set; } = null!;

    protected abstract bool Dirty { get; }
    protected abstract string CancelTitle { get; }
    protected abstract string DiscardMessage { get; }

    private async Task<bool> CanLeaveAsync() => !Busy && (!Dirty || await ConfirmAsync(CancelTitle, DiscardMessage));

    protected async Task BeforeLeaveAsync(LocationChangingContext context)
    {
        if (await Auth.GetTokenAsync() is not null && !await CanLeaveAsync()) context.PreventNavigation();
    }

    protected async Task CancelAsync()
    {
        if (await CanLeaveAsync()) Dialog.Cancel();
    }

    protected Task KeyAsync(KeyboardEventArgs args) => args.Key == "Escape" ? CancelAsync() : Task.CompletedTask;
}
