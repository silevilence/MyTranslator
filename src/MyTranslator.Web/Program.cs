using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.Localization;
using MudBlazor.Services;
using MyTranslator.Shared.Services;
using MyTranslator.Web;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

builder.Services.AddLocalization();
builder.Services.AddAuthorizationCore();
builder.Services.AddMudServices(options =>
{
    options.SnackbarConfiguration.PositionClass = MudBlazor.Defaults.Classes.Position.BottomLeft;
    options.SnackbarConfiguration.VisibleStateDuration = 3000;
    options.SnackbarConfiguration.MaxDisplayedSnackbars = 2;
});
builder.Services.AddTransient<MudBlazor.MudLocalizer, ChineseMudLocalizer>();
builder.Services.AddLocalizationInterceptor<MudBlazor.DefaultLocalizationInterceptor>(sp =>
    new MudBlazor.DefaultLocalizationInterceptor(
        sp.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>(),
        sp.GetRequiredService<MudBlazor.MudLocalizer>()) { IgnoreDefaultEnglish = true });

// 共享服务（RCL，Web 与桌面端共用）
builder.Services.AddScoped<TokenStore>();
builder.Services.AddScoped<AuthStateProvider>();
builder.Services.AddScoped<AuthenticationStateProvider>(sp => sp.GetRequiredService<AuthStateProvider>());
builder.Services.AddScoped<ApiClient>();
builder.Services.AddScoped<WorkbenchClient>();
builder.Services.AddScoped<ApiErrorMessageProvider>();
builder.Services.AddScoped<ImportExportService>();
builder.Services.AddScoped<TranslationRunService>();
builder.Services.AddScoped<ProviderConfigService>();
builder.Services.AddScoped<ReviewRunService>();
builder.Services.AddScoped<ProviderSelectionState>();
builder.Services.AddScoped<TermService>();
builder.Services.AddScoped<TmComparisonService>();
builder.Services.AddScoped<SegmentEditingService>();
builder.Services.AddScoped<EditorDiagnosticsService>();
builder.Services.AddScoped<TokenManagementService>();
builder.Services.AddScoped<ThemeService>();

builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
await builder.Build().RunAsync();
