using System.Net.Http.Json;
using System.Text.Json;

namespace MyTranslator.Api.Tests;

public sealed partial class SpiderTests
{
    private static object SourceRequest(JsonElement preview, string mode, params string[] chapters) => new
    {
        extractionRevision = preview.GetProperty("extractionRevision").GetInt32(),
        version = preview.GetProperty("version").GetString(), mode, chapterIds = chapters
    };

    [Fact]
    public async Task AppendReordersByIdOnlyAddsSelectionAndPreservesLocalProofreading()
    {
        using var factory = new ApiFactory();
        var server = new SpiderServer();
        using var client = Client(factory, server);
        var id = await ImportBook(client);
        var path = $"/api/tasks/{id}/spider/source";
        var rows = await Segments(client, id);
        var second = server.Chapters[1];
        var intro = server.Chapters[0];
        server.Chapters = [second, new("new", "雪", [new(0, "風")]), intro, new("later", "雪", [new(0, "夏")])];
        var stale = await client.GetFromJsonAsync<JsonElement>(path);
        await Edit(client, id, rows[1], "保留草稿");
        await Edit(client, id, rows[2], "落雪", true);
        await Error(await client.PostAsJsonAsync(path, SourceRequest(stale, "append", "new")), 409, "spider_conflict");
        var preview = await client.GetFromJsonAsync<JsonElement>(path);
        Assert.True(preview.GetProperty("reordered").GetBoolean());
        Assert.Equal(4, preview.GetProperty("chapters").GetArrayLength());
        Assert.Equal(5, (await Segments(client, id)).Length);
        var request = SourceRequest(preview, "append", "new");
        var summary = await Post(client, path, request);
        Assert.Equal(2, summary.GetProperty("extractionRevision").GetInt32());
        Assert.Equal(3, summary.GetProperty("counts").GetProperty("chapters").GetInt32());
        var updated = await Segments(client, id);
        Assert.Equal(6, updated.Length);
        Assert.Equal(rows[2].GetProperty("id").GetGuid(), updated[0].GetProperty("id").GetGuid());
        Assert.Equal("confirmed", updated[0].GetProperty("confirmationStatus").GetString());
        Assert.Equal("落雪", updated[0].GetProperty("targetText").GetString());
        Assert.Equal("風", updated[3].GetProperty("sourceText").GetString());
        Assert.Equal("保留草稿", updated[5].GetProperty("targetText").GetString());
        Assert.Equal(Enumerable.Range(1, 6), updated.Select(r => r.GetProperty("order").GetInt32()));
        await Error(await client.PostAsJsonAsync(path, request), 409, "extraction_revision_changed");
        preview = await client.GetFromJsonAsync<JsonElement>(path);
        Assert.Equal("later", Assert.Single(preview.GetProperty("chapters").EnumerateArray()).GetProperty("chapterId").GetString());
        await Error(await client.PostAsJsonAsync(path, SourceRequest(preview, "append", "new")), 422, "spider_invalid_data");
        Assert.Equal(2, (await client.GetFromJsonAsync<JsonElement>($"/api/tasks/{id}/spider/changes")).GetProperty("items").GetArrayLength());
        Assert.Empty(server.Sent);
    }
}
