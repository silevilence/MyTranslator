using System.Net.Http.Json;
using System.Text.Json;

namespace MyTranslator.Api.Tests;

public sealed partial class SpiderTests
{
    private const string Imports = "/api/tasks/imports/spider";
    private static object ImportBody => new { serviceUrl = Origin, token = Token, remoteId = "book-a" };

    private sealed record Paragraph(int ParagraphIndex, string SourceText, string? TranslatedText = null,
        string Status = "pending", string Version = "p1");
    private sealed record Chapter(string ChapterId, string Title, Paragraph[] Paragraphs,
        string VolumeTitle = "巻一", string? TranslatedTitle = null, string Version = "c1");

    private sealed partial class SpiderServer
    {
        public Chapter[] Chapters { get; set; } =
        [
            new("intro", "雪", [new(0, "**冬**", "**冬天**", "translated"), new(1, "扉", null, "skipped"), new(2, "雪")]),
            new("二", "雪", [new(0, "雪"), new(1, "| 植物 | 花 |\n| --- | --- |\n| 木 | 桜 |"), new(2, "朝\n夜")])
        ];

        private object Materials() => new
        {
            chapters = Chapters,
            volumes = new[] { new { source = "巻一", version = VolumeVersion, translation = Volume } },
            metadata = new { source = new { title = "冬日", author = "作者", description = "あらすじ", tags = new[] { "雪", "桜" } },
                translation = Metadata, version = MetaVersion }
        };
    }

    private static async Task<Guid> ImportBook(HttpClient client) =>
        (await Post(client, Imports, ImportBody)).GetProperty("taskId").GetGuid();

    private static async Task<JsonElement[]> Segments(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<JsonElement>($"/api/tasks/{id}/segments")).GetProperty("items").EnumerateArray().ToArray();

    [Fact]
    public async Task ImportKeepsRemoteParagraphsChaptersAndExistingTranslations()
    {
        using var factory = new ApiFactory();
        var server = new SpiderServer();
        using var client = Client(factory, server);
        var id = await ImportBook(client);
        var task = await client.GetFromJsonAsync<JsonElement>($"/api/tasks/{id}");
        Assert.Equal("spider", task.GetProperty("source").GetProperty("kind").GetString());
        Assert.Equal("ja", task.GetProperty("sourceLanguage").GetString());
        Assert.Equal(2, task.GetProperty("counts").GetProperty("chapters").GetInt32());
        var segments = await Segments(client, id);
        Assert.Equal(5, segments.Length);
        Assert.Equal("<x1>冬天</x1>", segments[0].GetProperty("targetText").GetString());
        Assert.Equal("translated", segments[0].GetProperty("confirmationStatus").GetString());
        Assert.Equal("雪", segments[1].GetProperty("sourceText").GetString());
        Assert.Equal("雪", segments[2].GetProperty("sourceText").GetString());
        Assert.NotEqual(segments[1].GetProperty("chapter").GetProperty("id").GetGuid(), segments[2].GetProperty("chapter").GetProperty("id").GetGuid());
        Assert.Contains("桜", segments[3].GetProperty("sourceText").GetString());
        Assert.DoesNotContain("|", segments[3].GetProperty("sourceText").GetString());
        Assert.Contains("夜", segments[4].GetProperty("sourceText").GetString());
        await Error(await client.PostAsJsonAsync(Imports, ImportBody), 409, "spider_already_imported");
        server.ValidToken = "renewed";
        var renew = $"/api/tasks/{id}/spider/credentials";
        await Error(await client.PostAsJsonAsync(renew, new { token = "grant-b" }), 403, "spider_forbidden");
        await Error(await client.PostAsJsonAsync(renew, new { token = Token }), 422, "spider_token_invalid");
        Assert.Equal(id, (await Post(client, renew, new { token = "renewed" })).GetProperty("localTaskId").GetGuid());
        Assert.Equal(segments[0].GetRawText(), (await Segments(client, id))[0].GetRawText());
    }

    [Fact]
    public async Task InvalidMappingOrChangedGrantCannotLeavePartialTask()
    {
        using var factory = new ApiFactory();
        var server = new SpiderServer();
        using var client = Client(factory, server);
        await Error(await client.PostAsJsonAsync(Imports, new { serviceUrl = Origin, token = "grant-b", remoteId = "book-a" }), 403, "spider_forbidden");
        server.Chapters[1] = server.Chapters[0];
        await Error(await client.PostAsJsonAsync(Imports, ImportBody), 422, "spider_invalid_data");
        Assert.Empty((await client.GetFromJsonAsync<JsonElement>("/api/tasks")).GetProperty("items").EnumerateArray());
    }
}
