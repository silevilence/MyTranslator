using System.Net.Http.Json;
using System.Text.Json;

namespace MyTranslator.Api.Tests;

public sealed partial class SpiderTests
{
    [Fact]
    public async Task RevisionRefusesUnknownReceiptsAndRollsBackAnEmptyBook()
    {
        using var factory = new ApiFactory();
        var server = new SpiderServer();
        using var client = Client(factory, server);
        var id = await ImportBook(client);
        var path = $"/api/tasks/{id}/spider/";
        var selected = await Edit(client, id, (await Segments(client, id))[1], "未发出", true);
        var saved = await Segments(client, id);
        var original = server.Chapters;
        server.Chapters = [];
        var preview = await client.GetFromJsonAsync<JsonElement>(path + "source");
        await Error(await client.PostAsJsonAsync(path + "source", SourceRequest(preview, "revise")), 422, "spider_invalid_data");
        Assert.Equal(saved.Select(p => p.GetRawText()), (await Segments(client, id)).Select(p => p.GetRawText()));
        Assert.Empty((await client.GetFromJsonAsync<JsonElement[]>(path + "archive"))!);
        server.Chapters = original;
        server.DropReceipt = true;
        await Error(await client.PostAsJsonAsync(path + "segments", new { extractionRevision = 1, items = new[] { selected } }), 502, "spider_unavailable");
        server.Chapters = [original[0]];
        preview = await client.GetFromJsonAsync<JsonElement>(path + "source");
        await Error(await client.PostAsJsonAsync(path + "source", SourceRequest(preview, "revise")), 409, "spider_receipt_pending");
        Assert.Equal(5, (await Segments(client, id)).Length);
    }

    [Fact]
    public async Task RevisionUsesSurroundingTextToKeepDistinctRepeatedLinesAndFlagsChangedRemoteTranslation()
    {
        using var factory = new ApiFactory();
        var server = new SpiderServer { Chapters = [
            new("a", "山", [new(0, "山"), new(1, "同じ"), new(2, "川"), new(3, "同じ"), new(4, "森")])
        ] };
        using var client = Client(factory, server);
        var id = await ImportBook(client);
        var path = $"/api/tasks/{id}/spider/";
        var old = await Segments(client, id);
        await Edit(client, id, old[1], "甲", true);
        await Edit(client, id, old[3], "乙");
        server.Chapters = [new("a", "山", [new(0, "風"), new(1, "山"), new(2, "同じ", "丙", "translated", "r2"),
            new(3, "川"), new(4, "同じ"), new(5, "森")])];
        var preview = await client.GetFromJsonAsync<JsonElement>(path + "source");
        await Post(client, path + "source", SourceRequest(preview, "revise"));
        var rows = await Segments(client, id);
        Assert.Equal("甲", rows[2].GetProperty("targetText").GetString());
        Assert.Equal("乙", rows[4].GetProperty("targetText").GetString());
        var items = (await client.GetFromJsonAsync<JsonElement>(path + "changes")).GetProperty("items");
        Assert.Equal("conflict", items[0].GetProperty("status").GetString());
        Assert.Equal("丙", items[0].GetProperty("remoteText").GetString());
        Assert.Equal("ready", items[1].GetProperty("status").GetString());
        // 尚未处理冲突时再次同步章名，不能把冲突行变为可直接覆盖的普通待提交行。
        server.Chapters[0] = server.Chapters[0] with { Title = "春山" };
        server.Chapters[0].Paragraphs[2] = server.Chapters[0].Paragraphs[2] with { Version = "r3" };
        preview = await client.GetFromJsonAsync<JsonElement>(path + "source");
        await Post(client, path + "source", SourceRequest(preview, "revise"));
        var change = (await client.GetFromJsonAsync<JsonElement>(path + "changes")).GetProperty("items")[0];
        Assert.Equal("conflict", change.GetProperty("status").GetString());
        Assert.Equal("r3", change.GetProperty("remoteVersion").GetString());
        await Error(await client.PostAsJsonAsync(path + "segments", new { extractionRevision = 3, items = new[] { change } }),
            409, "spider_conflict");
        Assert.Empty(server.Sent);
    }

    [Fact]
    public async Task ReviseKeepsDistinctMatchesAndArchivesAmbiguousRemovedOrChangedTranslations()
    {
        using var factory = new ApiFactory("Development", null, translationProvider: new ReviewApiTests.ReviewTestChatClient());
        var server = new SpiderServer { Chapters = [
            new("intro", "冬", [new(0, "雪", "初雪", "translated"), new(1, "同じ"), new(2, "同じ"), new(3, "朝"), new(4, "春"), new(5, "夜")]),
            new("gone", "別章", [new(0, "花", "繁花", "translated")])
        ] };
        using var client = Client(factory, server);
        var id = await ImportBook(client);
        var path = $"/api/tasks/{id}/spider/";
        var old = await Segments(client, id);
        var snow = await Edit(client, id, old[0], "白雪", true);
        await Edit(client, id, old[1], "第一句");
        await Edit(client, id, old[2], "第二句", true);
        await Edit(client, id, old[3], "清晨");
        await Edit(client, id, old[5], "入夜");
        var run = await Post(client, $"/api/tasks/{id}/review-runs", new { extractionRevision = 1, sourceLanguage = "ja", targetLanguage = "zh-CN" });
        await SpecializedTestApi.Wait(client, id, run.GetProperty("runId").GetGuid(), "review-runs");
        server.Chapters = [new("intro", "冬", [new(0, "風"), new(1, "雪", "初雪", "translated", "moved"),
            new(2, "同じ"), new(3, "朝焼け"), new(4, "春")])];
        var preview = await client.GetFromJsonAsync<JsonElement>(path + "source");
        Assert.Equal(2, preview.GetProperty("chapters").GetArrayLength());
        Assert.Equal(2, preview.GetProperty("paragraphs").EnumerateArray().Count(p =>
            p.GetProperty("oldIndex").ValueKind == JsonValueKind.Number && p.GetProperty("newIndex").ValueKind == JsonValueKind.Number));
        Assert.Equal(7, (await Segments(client, id)).Length);
        Assert.Empty((await client.GetFromJsonAsync<JsonElement[]>(path + "archive"))!);
        var input = SourceRequest(preview, "revise");
        server.Chapters[0].Paragraphs[0] = new(0, "雨");
        await Error(await client.PostAsJsonAsync(path + "source", input), 409, "spider_conflict");
        server.Chapters[0].Paragraphs[0] = new(0, "風");
        await Post(client, path + "source", input);
        var rows = await Segments(client, id);
        Assert.Equal(5, rows.Length);
        Assert.Equal(old[0].GetProperty("id").GetGuid(), rows[1].GetProperty("id").GetGuid());
        Assert.Equal("白雪", rows[1].GetProperty("targetText").GetString());
        Assert.Equal("confirmed", rows[1].GetProperty("confirmationStatus").GetString());
        Assert.Null(rows[2].GetProperty("targetText").GetString());
        Assert.Null(rows[3].GetProperty("targetText").GetString());
        var archive = await client.GetFromJsonAsync<JsonElement[]>(path + "archive");
        Assert.Equal(["第一句", "第二句", "清晨", "入夜", "繁花"], archive!.Select(a => a.GetProperty("translatedText").GetString()));
        var opinions = await client.GetFromJsonAsync<JsonElement[]>(path + "reviews");
        Assert.Contains(opinions!, o => o.GetProperty("localId").ValueKind != JsonValueKind.Null && o.GetProperty("stale").GetBoolean());
        await Error(await client.PostAsJsonAsync(path + "segments", new { extractionRevision = 1, items = new[] { snow } }), 409, "extraction_revision_changed");
        Assert.Empty(server.Sent);
        var change = (await client.GetFromJsonAsync<JsonElement>(path + "changes")).GetProperty("items")[0];
        var sent = await Post(client, path + "segments", new { extractionRevision = 2, items = new[] { change } });
        Assert.Equal("saved", sent.GetProperty("results")[0].GetProperty("status").GetString());
        Assert.Null(server.Chapters[0].Paragraphs[0].TranslatedText);
        Assert.Equal("白雪", server.Chapters[0].Paragraphs[1].TranslatedText);
        Assert.Equal("雪", server.Chapters[0].Paragraphs[1].SourceText);
    }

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
