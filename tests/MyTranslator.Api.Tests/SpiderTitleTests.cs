using System.Net.Http.Json;
using System.Text.Json;

namespace MyTranslator.Api.Tests;

public sealed partial class SpiderTests
{
    private sealed partial class SpiderServer
    {
        public string? Volume { get; set; }
        public string VolumeVersion { get; set; } = "v1";
        public string MetaVersion { get; set; } = "m1";
        public object Metadata { get; set; } = new { tags = Array.Empty<string>() };

        private HttpResponseMessage SaveTitle(JsonElement payload)
        {
            var translation = payload.GetProperty("translation");
            var version = payload.GetProperty("version").GetString();
            switch (payload.GetProperty("kind").GetString())
            {
                case "metadata":
                    Assert.Equal(MetaVersion, version);
                    Metadata = translation;
                    MetaVersion = "m2";
                    break;
                case "volume":
                    Assert.Equal(VolumeVersion, version);
                    Assert.Equal("巻一", payload.GetProperty("source").GetString());
                    Volume = translation.GetString();
                    VolumeVersion = "v2";
                    break;
                case "chapter":
                    var index = Array.FindIndex(Chapters, c => c.ChapterId == payload.GetProperty("chapterId").GetString());
                    Assert.Equal(Chapters[index].Version, version);
                    Chapters[index] = Chapters[index] with { TranslatedTitle = translation.GetString(), Version = "c2" };
                    break;
                default: throw new InvalidOperationException();
            }
            return Json(new { status = "saved" });
        }
    }

    [Fact]
    public async Task TitleUpdatesUseChapterIdentityDistinctVolumesOrderedTagsAndVersions()
    {
        var server = new SpiderServer();
        using var factory = new ApiFactory();
        using var client = Client(factory, server);
        var path = $"/api/tasks/{await ImportBook(client)}/spider/titles";
        var titles = await client.GetFromJsonAsync<JsonElement[]>(path);
        Assert.Equal(4, titles!.Length);
        await Post(client, path, new { kind = "volume", key = "巻一", version = "v1", translations = new[] { "第一卷" } });
        Assert.Equal("第一卷", server.Volume);
        var chapter = new { kind = "chapter", key = "二", version = "c1", translations = new[] { "第二场雪" } };
        await Post(client, path, chapter);
        Assert.Null(server.Chapters[0].TranslatedTitle);
        Assert.Equal("第二场雪", server.Chapters[1].TranslatedTitle);
        await Error(await client.PostAsJsonAsync(path, chapter with { translations = new[] { "旧标题" } }), 409, "spider_conflict");
        Assert.Equal("第二场雪", server.Chapters[1].TranslatedTitle);
        var metadata = new { kind = "metadata", key = "metadata", version = "m1", translations = new[] { "冬天", "作家", "简介", "雪", "樱花" } };
        await Error(await client.PostAsJsonAsync(path, metadata with { translations = new[] { "冬天" } }), 422, "spider_invalid_data");
        var saved = await Post(client, path, metadata);
        Assert.Equal("m2", saved.GetProperty("version").GetString());
        Assert.Equal("樱花", saved.GetProperty("fields")[4].GetProperty("translation").GetString());
        Assert.Equal("雪", saved.GetProperty("fields")[3].GetProperty("translation").GetString());
    }
}
