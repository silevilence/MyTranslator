using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MyTranslator.Shared.Resources;
using Microsoft.Extensions.Localization;
using MudBlazor;
using MyTranslator.Shared.Components;
using MyTranslator.Shared.Services;

namespace MyTranslator.Shared.Tests;

public sealed class SpiderPanelTests
{
    [Fact]
    public void OnlyAnExplicitYesCanWriteOrDiscard()
    {
        Assert.True(SpiderPanelBase.IsConfirmed(DialogResult.Ok(true)));
        Assert.False(SpiderPanelBase.IsConfirmed(DialogResult.Ok(false)));
        Assert.False(SpiderPanelBase.IsConfirmed(DialogResult.Cancel()));
        Assert.False(SpiderPanelBase.IsConfirmed(null));
    }

    [Fact]
    public void SpiderResourcesAndErrorsResolveToChineseText()
    {
        var factory = new ResourceManagerStringLocalizerFactory(Options.Create(new LocalizationOptions()), NullLoggerFactory.Instance);
        var messages = new StringLocalizer<SpiderSource>(factory);
        Assert.Equal("查看旧译", messages["Archive"].Value);
        var errors = new ApiErrorMessageProvider(new StringLocalizer<Errors>(factory));
        Assert.Contains("接收上限", errors.ForError(413, "spider_batch_too_large"));
        Assert.Contains("令牌", errors.ForError(422, "spider_token_invalid"));
        Assert.Contains("恢复回执", errors.ForError(409, "spider_receipt_pending"));
    }
}
