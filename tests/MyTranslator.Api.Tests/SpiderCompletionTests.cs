using System.Net.Http.Json;
using System.Text.Json;

namespace MyTranslator.Api.Tests;

public sealed partial class SpiderTests
{
    private sealed partial class SpiderServer
    {
        public string[] Issues { get; set; } = [];
    }

    [Fact]
    public async Task LocalProgressRemoteCompletionAndPendingEditsStayIndependent()
    {
        var server = new SpiderServer
        {
            Chapters = [new("c", "章", [new(0, "雪", "大雪", "translated")])],
            Issues = ["卷标题缺译 · 巻一", "审核意见待处理 · a"]
        };
        using var factory = new ApiFactory();
        using var client = Client(factory, server);
        var id = await ImportBook(client);
        var path = $"/api/tasks/{id}/spider/completion";
        var result = await client.GetFromJsonAsync<JsonElement>(path);
        Assert.False(result.GetProperty("complete").GetBoolean());
        Assert.Equal(1, result.GetProperty("localCompleted").GetInt32());
        Assert.Equal(1, result.GetProperty("localTotal").GetInt32());
        Assert.Equal(0, result.GetProperty("unsynced").GetInt32());
        Assert.Equal(2, result.GetProperty("issues").GetArrayLength());
        server.Issues = [];
        await Edit(client, id, (await Segments(client, id))[0], "新雪");
        var refreshed = await client.GetFromJsonAsync<JsonElement>(path);
        Assert.True(refreshed.GetProperty("complete").GetBoolean());
        Assert.Equal(1, refreshed.GetProperty("unsynced").GetInt32());
        server.ValidToken = "rotated";
        await Error(await client.GetAsync(path), 422, "spider_token_invalid");
    }
}
