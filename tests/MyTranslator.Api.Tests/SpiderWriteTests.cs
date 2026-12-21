using System.Net.Http.Json;
using System.Text.Json;

namespace MyTranslator.Api.Tests;

public sealed partial class SpiderTests
{
    private sealed partial class SpiderServer
    {
        public List<JsonElement> Sent { get; } = [];
        public bool DropReceipt { get; set; }
        private readonly Dictionary<Guid, object> _receipts = [];

        private HttpResponseMessage Save(JsonElement batch)
        {
            Sent.Add(batch);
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
