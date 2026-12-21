using System.Net.Http.Json;
using System.Text.Json;

namespace MyTranslator.Api.Tests;

public sealed partial class SpiderTests
{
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
