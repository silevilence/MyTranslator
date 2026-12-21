using System.Net.Http.Json;
using System.Text.Json;

namespace MyTranslator.Api.Tests;

public sealed partial class SpiderTests
{
    [Fact]
    public async Task TranslationCanTargetOnlySelectedMissingSegmentsAfterRevision()
    {
        using var model = new TaskReferenceTests.ReferenceHandler("openai");
        using var factory = new ApiFactory("Development", null, translationHandler: model);
        var server = new SpiderServer { Chapters = [new("one", "章", [new(0, "冬", "冬天", "translated"), new(1, "雪")])] };
        using var client = Client(factory, server);
        var id = await ImportBook(client);
        var source = $"/api/tasks/{id}/spider/source";
        server.Chapters = [new("one", "章", [new(0, "山"), new(1, "冬", "冬天", "translated"), new(2, "風"), new(3, "林")])];
        await Post(client, source, SourceRequest(await client.GetFromJsonAsync<JsonElement>(source), "revise"));
        var path = $"/api/tasks/{id}/translation-runs";
        object Selection(params int[] segmentOrders) => new { extractionRevision = 2, sourceLanguage = "ja", targetLanguage = "zh-CN", segmentOrders };
        await Error(await client.PostAsJsonAsync(path, Selection(1, 5)), 400, "invalid_segment_selection");
        await Error(await client.PostAsJsonAsync(path, Selection(1, 1)), 400, "invalid_segment_selection");
        await Error(await client.PostAsJsonAsync(path, new { extractionRevision = 2, targetLanguage = "zh-CN", segmentOrders = "2" }),
            400, "invalid_segment_selection");
        await Error(await client.PostAsJsonAsync(path, Selection()), 400, "invalid_segment_selection");
        await Error(await client.PostAsJsonAsync(path, Selection(2)), 409, "no_segments_to_translate");
        var run = await Post(client, path, Selection(1, 2, 4));
        var done = await SpecializedTestApi.Wait(client, id, run.GetProperty("runId").GetGuid());
        Assert.Equal("completed", done.GetProperty("status").GetString());
        Assert.Equal(2, done.GetProperty("selection").GetProperty("selectedSegments").GetInt32());
        Assert.Equal(1, done.GetProperty("selection").GetProperty("skippedExistingSegments").GetInt32());
        Assert.Equal("created", (await client.GetFromJsonAsync<JsonElement>($"/api/tasks/{id}")).GetProperty("status").GetString());
        var result = await Segments(client, id);
        Assert.Equal(["苹果", "冬天", null, "苹果"], result.Select(s => s.GetProperty("targetText").GetString()));
        Assert.Empty(server.Sent);
    }

    private sealed record Term(string Id, string SourceTerm, string? TargetTerm, string Status = "confirmed", string Version = "t1");

    private sealed partial class SpiderServer
    {
        public Term[] Terms { get; set; } =
        [
            new("a", "雪", "雪花"), new("b", "桜", null),
            new("c", "朝", "早晨", "pending"), new("d", "夜", "夜晚", "excluded")
        ];
    }

    [Fact]
    public async Task TranslationUsesOnlyMissingSegmentsAndApplicableBookTerms()
    {
        using var model = new TaskReferenceTests.ReferenceHandler("openai");
        using var factory = new ApiFactory("Development", null, translationHandler: model);
        var server = new SpiderServer
        {
            Chapters = [new("one", "章", [new(0, "桜", "樱", "translated"), new(1, "雪の朝と夜"), new(2, "桜", null, "skipped")])]
        };
        using var client = Client(factory, server);
        var id = await ImportBook(client);
        var terms = await client.GetFromJsonAsync<JsonElement[]>($"/api/tasks/{id}/spider/terms");
        Assert.Equal(4, terms!.Length);
        Assert.Equal("a", Assert.Single(terms, t => t.GetProperty("imported").GetBoolean()).GetProperty("id").GetString());
        Assert.Empty((await client.GetFromJsonAsync<JsonElement>("/api/terms")).GetProperty("items").EnumerateArray());
        var run = await Post(client, $"/api/tasks/{id}/translation-runs",
            new { extractionRevision = 1, sourceLanguage = "ja", targetLanguage = "zh-CN" });
        var finished = await SpecializedTestApi.Wait(client, id, run.GetProperty("runId").GetGuid());
        Assert.Equal("completed", finished.GetProperty("status").GetString());
        var input = Assert.Single(model.Requests).GetProperty("messages")[1].GetProperty("content").GetString()!;
        Assert.DoesNotContain(Token, input);
        var sent = Assert.Single(JsonSerializer.Deserialize<JsonElement>(input).GetProperty("segments").EnumerateArray());
        Assert.Equal("雪の朝と夜", sent.GetProperty("sourceText").GetString());
        Assert.Equal("雪花", Assert.Single(sent.GetProperty("terms").EnumerateArray()).GetProperty("targetTerm").GetString());
        var segments = await Segments(client, id);
        Assert.Equal("樱", segments[0].GetProperty("targetText").GetString());
        Assert.Equal("苹果", segments[1].GetProperty("targetText").GetString());
        Assert.Null(server.Chapters[0].Paragraphs[1].TranslatedText);
    }
}
