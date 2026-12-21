using System.Net.Http.Json;
using System.Text.Json;

namespace MyTranslator.Api.Tests;

public sealed partial class SpiderTests
{
    private sealed partial class SpiderServer
    {
        public List<JsonElement> Sent { get; } = [];
        public bool DropReceipt { get; set; }
        public bool RejectSize { get; set; }
        private readonly Dictionary<Guid, object> _receipts = [];

        private HttpResponseMessage Save(JsonElement batch)
        {
            Sent.Add(batch);
            if (RejectSize) return new(System.Net.HttpStatusCode.RequestEntityTooLarge);
            var requestId = batch.GetProperty("requestId").GetGuid();
            if (_receipts.TryGetValue(requestId, out var receipt)) return Json(receipt);
            var results = new List<object>();
            foreach (var item in batch.GetProperty("items").EnumerateArray())
            {
                var chapterId = item.GetProperty("chapterId").GetString();
                var paragraphIndex = item.GetProperty("paragraphIndex").GetInt32();
                var chapter = Chapters.SingleOrDefault(c => c.ChapterId == chapterId);
                var row = chapter?.Paragraphs.SingleOrDefault(p => p.ParagraphIndex == paragraphIndex);
                var status = row is null ? "missing" :
                    row.Version != item.GetProperty("version").GetString() ? "conflict" : "saved";
                if (row is not null && status == "saved")
                    chapter!.Paragraphs[Array.IndexOf(chapter.Paragraphs, row)] = row with
                    {
                        TranslatedText = item.GetProperty("translatedText").GetString(),
                        Version = Guid.NewGuid().ToString(), Status = "translated"
                    };
                results.Add(new { index = results.Count, chapterId, paragraphIndex, status });
            }
            _receipts.Add(requestId, new { results });
            if (DropReceipt) throw new HttpRequestException();
            return Json(new { results });
        }
    }

    private static async Task<object> Edit(HttpClient client, Guid task, JsonElement row, string target, bool confirm = false, int revision = 1)
    {
        var id = row.GetProperty("id").GetGuid();
        var response = await client.PutAsJsonAsync($"/api/tasks/{task}/segments/{id}", new
        {
            extractionRevision = revision, version = row.GetProperty("version").GetInt32(), targetText = target,
            confirmationStatus = confirm ? "confirmed" : "translated", sourceLanguage = "ja", targetLanguage = "zh-CN"
        });
        response.EnsureSuccessStatusCode();
        return new { segmentId = id, version = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetInt32() };
    }

    [Fact]
    public async Task OversizedAndRejectedBatchesCanBeReselectedWithoutReplayingAnyReceipt()
    {
        using var factory = new ApiFactory();
        var server = new SpiderServer();
        using var client = Client(factory, server);
        var id = await ImportBook(client);
        var path = $"/api/tasks/{id}/spider/";
        async Task<object> Change(string text) => new { extractionRevision = 1, items = new[] {
            await Edit(client, id, (await Segments(client, id))[1], text) } };
        var big = await Change(new string('文', 1_410_000));
        await Error(await client.PostAsJsonAsync(path + "segments", big), 413, "spider_batch_too_large");
        Assert.Empty(server.Sent);
        var space = await Change("\n译文\n");
        await Error(await client.PostAsJsonAsync(path + "segments", space), 422, "spider_outer_whitespace");
        var small = await Change("小批次");
        server.RejectSize = true;
        await Error(await client.PostAsJsonAsync(path + "segments", small), 413, "spider_batch_too_large");
        server.RejectSize = false;
        var receipt = await Post(client, path + "segments", small);
        Assert.Equal("saved", receipt.GetProperty("results")[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task MixedMarkdownDoesNotExposeFencedCodeToTranslation()
    {
        using var factory = new ApiFactory();
        const string code = "```cs\nint shield = 42;\n```";
        var server = new SpiderServer { Chapters = [new("a", "山", [new(0, "雪\n" + code + "\n月")])] };
        using var client = Client(factory, server);
        var id = await ImportBook(client);
        var row = Assert.Single(await Segments(client, id));
        var text = row.GetProperty("sourceText").GetString()!;
        Assert.DoesNotContain("shield", text);
        var update = await Edit(client, id, row, text.Replace("雪", "白雪").Replace("月", "明月"));
        await Post(client, $"/api/tasks/{id}/spider/segments", new { extractionRevision = 1, items = new[] { update } });
        Assert.Equal("白雪\n" + code + "\n明月", server.Chapters[0].Paragraphs[0].TranslatedText);
    }

    [Fact]
    public async Task SelectedChangesRestoreMarkdownAndDoNotAffectTheOtherChapter()
    {
        var server = new SpiderServer();
        using var factory = new ApiFactory();
        using var client = Client(factory, server);
        var id = await ImportBook(client);
        var prefix = $"/api/tasks/{id}/spider";
        var rows = await Segments(client, id);
        await Edit(client, id, rows[1], "未提交");
        var snow = await Edit(client, id, rows[2], "初雪", true);
        var table = await Edit(client, id, rows[3], rows[3].GetProperty("sourceText").GetString()!.Replace("桜", "樱花"));
        var changes = await client.GetFromJsonAsync<JsonElement>(prefix + "/changes");
        Assert.Equal(3, changes.GetProperty("items").GetArrayLength());
        Assert.Equal([1, 2, 2], changes.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("chapterOrder").GetInt32()));
        const string expected = "| 植物 | 花 |\n| --- | --- |\n| 木 | 樱花 |";
        Assert.Equal(expected, changes.GetProperty("items")[2].GetProperty("translatedText").GetString());
        var sent = await Post(client, prefix + "/segments", new { extractionRevision = 1, items = new[] { snow, table } });
        Assert.All(sent.GetProperty("results").EnumerateArray(), r => Assert.Equal("saved", r.GetProperty("status").GetString()));
        Assert.Equal("未提交", Assert.Single(sent.GetProperty("items").EnumerateArray()).GetProperty("translatedText").GetString());
        Assert.Single(server.Sent);
        Assert.Equal("**冬天**", server.Chapters[0].Paragraphs[0].TranslatedText);
        Assert.Null(server.Chapters[0].Paragraphs[2].TranslatedText);
        Assert.Equal("初雪", server.Chapters[1].Paragraphs[0].TranslatedText);
        Assert.Equal(expected, server.Chapters[1].Paragraphs[1].TranslatedText);
        Assert.Equal("confirmed", (await Segments(client, id))[2].GetProperty("confirmationStatus").GetString());
    }
}
