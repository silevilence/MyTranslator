using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MyTranslator.Api.Tests;

public sealed partial class SpiderTests
{
    [Fact]
    public async Task RevertingToPreviousTextDoesNotHideAnUnresolvedConflict()
    {
        using var factory = new ApiFactory();
        var server = new SpiderServer();
        using var client = Client(factory, server);
        var id = await ImportBook(client);
        var path = $"/api/tasks/{id}/spider/";
        var update = await Edit(client, id, (await Segments(client, id))[0], "<x1>初冬</x1>");
        server.Chapters[0].Paragraphs[0] = new(0, "**冬**", "**深冬**", "translated", "r2");
        await Post(client, path + "segments", new { extractionRevision = 1, items = new[] { update } });
        await Edit(client, id, (await Segments(client, id))[0], "<x1>冬天</x1>");
        var changes = await client.GetFromJsonAsync<JsonElement>(path + "changes");
        Assert.Equal("conflict", Assert.Single(changes.GetProperty("items").EnumerateArray()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task ActiveRunAndStaleRevisionCannotSubmit()
    {
        var provider = new TranslationApiTests.BlockingTranslationProvider();
        using var factory = new ApiFactory("Development", null, translationProvider: provider);
        var server = new SpiderServer();
        using var client = Client(factory, server);
        var id = await ImportBook(client);
        var path = $"/api/tasks/{id}/spider/segments";
        var item = await Edit(client, id, (await Segments(client, id))[1], "雪花");
        var batch = new { extractionRevision = 1, items = new[] { item } };
        await Error(await client.PostAsJsonAsync(path, batch with { extractionRevision = 2 }), 409, "extraction_revision_changed");
        var run = await Post(client, $"/api/tasks/{id}/translation-runs", new { extractionRevision = 1, sourceLanguage = "ja", targetLanguage = "zh-CN" });
        try
        {
            await Error(await client.PostAsJsonAsync(path, batch), 409, "task_busy");
            Assert.Empty(server.Sent);
        }
        finally { provider.Release(); }
        await SpecializedTestApi.Wait(client, id, run.GetProperty("runId").GetGuid());
    }

    [Fact]
    public async Task ChangedSourceIsNotAnOverwritableConflict()
    {
        using var factory = new ApiFactory();
        var server = new SpiderServer();
        using var client = Client(factory, server);
        var id = await ImportBook(client);
        var path = $"/api/tasks/{id}/spider/segments";
        var item = await Edit(client, id, (await Segments(client, id))[2], "初雪");
        server.Chapters[1].Paragraphs[0] = new(0, "雨", Version: "new");
        var batch = new { extractionRevision = 1, items = new[] { item } };
        var result = await Post(client, path, batch);
        Assert.Equal("source_changed", result.GetProperty("items")[0].GetProperty("status").GetString());
        await Error(await client.PostAsJsonAsync(path, batch), 409, "spider_conflict");
        Assert.Null(server.Chapters[1].Paragraphs[0].TranslatedText);
    }

    [Theory]
    [InlineData("remote")]
    [InlineData("local")]
    public async Task MixedReceiptKeepsNewerTranslationUntilUserChooses(string choice)
    {
        using var factory = new ApiFactory();
        var server = new SpiderServer();
        using var client = Client(factory, server);
        var id = await ImportBook(client);
        var prefix = $"/api/tasks/{id}/spider";
        var rows = await Segments(client, id);
        var one = await Edit(client, id, rows[1], "初雪");
        var two = await Edit(client, id, rows[2], "雪花", true);
        var remote = server.Chapters[1].Paragraphs;
        remote[0] = new(0, "雪", "细雪", "translated", "v2");
        var batch = new { extractionRevision = 1, items = new[] { one, two } };
        var result = await Post(client, prefix + "/segments", batch);
        Assert.Equal("saved", result.GetProperty("results")[0].GetProperty("status").GetString());
        var conflict = Assert.Single(result.GetProperty("items").EnumerateArray());
        Assert.Equal("细雪", conflict.GetProperty("remoteText").GetString());
        Assert.Equal("雪花", conflict.GetProperty("translatedText").GetString());
        var request = new { extractionRevision = 1, segmentId = rows[2].GetProperty("id").GetGuid(), version = 2, remoteVersion = "v2", choice };
        remote[0] = new(0, "雪", "重雪", "translated", "v3");
        var changed = await Post(client, prefix + "/resolve", request);
        Assert.Equal("重雪", changed.GetProperty("items")[0].GetProperty("remoteText").GetString());
        var resolved = await Post(client, prefix + "/resolve", request with { remoteVersion = "v3" });
        Assert.Equal("重雪", remote[0].TranslatedText);
        if (choice == "remote")
        {
            Assert.Empty(resolved.GetProperty("items").EnumerateArray());
            var restored = (await Segments(client, id))[2];
            Assert.Equal("重雪", restored.GetProperty("targetText").GetString());
            Assert.Equal("translated", restored.GetProperty("confirmationStatus").GetString());
        }
        else
        {
            Assert.Equal("ready", resolved.GetProperty("items")[0].GetProperty("status").GetString());
            await Post(client, prefix + "/segments", new { extractionRevision = 1, items = new[] { two } });
            Assert.Equal("雪花", remote[0].TranslatedText);
            Assert.NotEqual(server.Sent[0].GetProperty("requestId").GetGuid(), server.Sent[1].GetProperty("requestId").GetGuid());
        }
    }

    [Fact]
    public async Task RestartReplaysExactReceiptButDoesNotMarkLaterEditsAsSent()
    {
        var connection = $"Data Source={Guid.NewGuid()};Mode=Memory;Cache=Shared;Pooling=False";
        await using var keep = new SqliteConnection(connection);
        await keep.OpenAsync();
        var server = new SpiderServer { DropReceipt = true };
        Guid id;
        using (var factory = new ApiFactory("Development", null, connectionString: connection))
        using (var client = Client(factory, server))
        {
            id = await ImportBook(client);
            var edited = await Edit(client, id, (await Segments(client, id))[2], "旧稿");
            var request = new { extractionRevision = 1, items = new[] { edited } };
            var path = $"/api/tasks/{id}/spider/segments";
            await Error(await client.PostAsJsonAsync(path, request), 502, "spider_unavailable");
            await Error(await client.PostAsJsonAsync(path, request), 409, "spider_receipt_pending");
            await Edit(client, id, (await Segments(client, id))[2], "新稿");
        }
        using var next = new ApiFactory("Development", null, connectionString: connection);
        using var after = Client(next, server);
        var prefix = $"/api/tasks/{id}/spider";
        var pending = (await after.GetFromJsonAsync<JsonElement>(prefix + "/changes")).GetProperty("pending");
        var retried = await Post(after, prefix + "/retry", new { extractionRevision = 1, requestId = pending.GetProperty("requestId") });
        Assert.Equal(JsonValueKind.Null, retried.GetProperty("pending").ValueKind);
        Assert.Equal("新稿", retried.GetProperty("items")[0].GetProperty("translatedText").GetString());
        Assert.Equal("旧稿", server.Chapters[1].Paragraphs[0].TranslatedText);
        Assert.Equal(2, server.Sent.Count);
        Assert.Equal(server.Sent[0].GetRawText(), server.Sent[1].GetRawText());
    }
}
