using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MyTranslator.Api.Tests;

public sealed partial class SpiderTests
{
    private const string Origin = "http://127.0.0.1:3001";
    private const string Preview = "/api/spider/preview";
    private const string Tasks = "/api/refined-translations/tasks";
    private const string Token = "test-grant-a";

    private sealed partial class SpiderServer : HttpMessageHandler
    {
        public string ExpectedOrigin { get; init; } = Origin;
        public string ValidToken { get; set; } = Token;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(ExpectedOrigin, request.RequestUri!.GetLeftPart(UriPartial.Authority));
            var path = request.RequestUri.AbsolutePath;
            var token = request.Headers.Authorization?.Parameter;
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            if (token == "denied") return new(HttpStatusCode.Forbidden);
            if (token != ValidToken && token != "grant-b") return new(HttpStatusCode.Unauthorized);
            var id = token == "grant-b" ? "book-b" : "book-a";
            if (path == Tasks)
                return Json(new { tasks = new[] { new { id, executionMode = "external", name = "冬日", sourceLang = "ja", targetLang = "zh-CN",
                    progress = new { total = 6, completed = 2, failed = 1 } } } });
            if (path == $"{Tasks}/{id}/materials") return Json(Materials());
            if (path == $"{Tasks}/{id}/terms") return Json(new { terms = Terms });
            if (path == $"{Tasks}/{id}/completion") return Json(new { complete = Issues.Length == 0, issues = Issues });
            if (path.StartsWith($"{Tasks}/{id}/reviews", StringComparison.Ordinal)) return await ReviewsAsync(request, ct);
            if (path == $"{Tasks}/{id}/term-translations")
                return SaveTerms(await request.Content!.ReadFromJsonAsync<JsonElement>(ct));
            if (path == $"{Tasks}/{id}/term-check")
                return CheckTerms(await request.Content!.ReadFromJsonAsync<JsonElement>(ct));
            if (path == $"{Tasks}/{id}/titles" && request.Method == HttpMethod.Put)
                return SaveTitle(await request.Content!.ReadFromJsonAsync<JsonElement>(ct));
            if (path == $"{Tasks}/{id}/segments")
                return Save(await request.Content!.ReadFromJsonAsync<JsonElement>(ct));
            throw new InvalidOperationException(path);
        }

        private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
    }

    private static HttpClient Client(ApiFactory factory, SpiderServer server, string? allowedOrigin = null)
    {
        var client = factory.WithWebHostBuilder(b =>
        {
            if (allowedOrigin is not null)
                b.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                    new Dictionary<string, string?> { ["Spider:AllowedOrigins:0"] = allowedOrigin }));
            b.ConfigureServices(s => s.AddHttpClient("Spider").ConfigurePrimaryHttpMessageHandler(() => server));
        }).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "sk-dev-" + new string('0', 32));
        return client;
    }

    private static async Task<JsonElement> Post(HttpClient client, string path, object data)
    {
        using var response = await client.PostAsJsonAsync(path, data);
        var json = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, json);
        Assert.DoesNotContain(Token, json);
        return JsonSerializer.Deserialize<JsonElement>(json);
    }

    private static async Task<JsonElement[]> ListItems(HttpClient client, string path) =>
        (await client.GetFromJsonAsync<JsonElement>(path)).GetProperty("items").EnumerateArray().ToArray();

    [Fact]
    public async Task PagedListsRejectMixedOrExpiredCursors()
    {
        using var factory = new ApiFactory();
        var server = new SpiderServer();
        using var client = Client(factory, server);
        var path = $"/api/tasks/{await ImportBook(client)}/spider/";
        var terms = path + "terms?live=true&limit=2";
        var page = await client.GetFromJsonAsync<JsonElement>(terms);
        var cursor = page.GetProperty("nextCursor").GetString();
        Assert.Equal(2, page.GetProperty("items").GetArrayLength());
        var next = await client.GetFromJsonAsync<JsonElement>(terms + "&cursor=" + cursor);
        Assert.Equal(JsonValueKind.Null, next.GetProperty("nextCursor").ValueKind);
        Assert.Equal("c", next.GetProperty("items")[0].GetProperty("id").GetString());
        await Error(await client.GetAsync(path + "titles?cursor=" + cursor), 400, "invalid_cursor");
        await Error(await client.GetAsync(path + "terms?limit=0"), 400, "invalid_pagination");
        server.Terms[1] = server.Terms[1] with { TargetTerm = "樱" };
        await Error(await client.GetAsync(terms + "&cursor=" + cursor), 400, "invalid_cursor");
    }

    private static async Task Error(HttpResponseMessage response, int status, string code)
    {
        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task ContainerServiceRequiresTheConfiguredSchemeHostAndPort()
    {
        const string service = "http://spider:3001";
        using var factory = new ApiFactory();
        using var client = Client(factory, new SpiderServer { ExpectedOrigin = service }, service);
        var preview = await Post(client, Preview, new { serviceUrl = service + "/", token = Token });
        Assert.Equal(service, preview.GetProperty("serviceUrl").GetString());
        Assert.Equal("book-a", preview.GetProperty("remoteId").GetString());
        foreach (var serviceUrl in new[] { "https://spider:3001", "http://spider:3000", "http://other:3001", service + "/admin" })
            await Error(await client.PostAsJsonAsync(Preview, new { serviceUrl, token = Token }), 400, "spider_invalid_url");
    }

    [Fact]
    public async Task PreviewIsScopedToTheExternalGrantAndDoesNotLeakIt()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory, new());
        var first = await Post(client, Preview, new { serviceUrl = Origin + "/", token = Token });
        Assert.Equal("book-a", first.GetProperty("remoteId").GetString());
        Assert.Equal("ja", first.GetProperty("sourceLanguage").GetString());
        Assert.Equal(2, first.GetProperty("completed").GetInt32());
        Assert.Equal(JsonValueKind.Null, first.GetProperty("localTaskId").ValueKind);
        var second = await Post(client, Preview, new { serviceUrl = Origin, token = "grant-b" });
        Assert.Equal("book-b", second.GetProperty("remoteId").GetString());
        await Error(await client.PostAsJsonAsync(Preview, new { serviceUrl = Origin, token = "expired" }), 422, "spider_token_invalid");
        await Error(await client.PostAsJsonAsync(Preview, new { serviceUrl = Origin, token = "denied" }), 403, "spider_forbidden");
        await Error(await client.PostAsJsonAsync(Preview, new { serviceUrl = "https://unknown.test", token = Token }), 400, "spider_invalid_url");
    }
}
