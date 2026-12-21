using System.Net.Http.Json;
using System.Text.Json;

namespace MyTranslator.Api.Tests;

public sealed partial class SpiderTests
{
    private sealed record Opinion(string Id, string ChapterId, int[] ParagraphIndices, string Severity,
        string Suggestion, string Resolution = "open", string? ResolutionNote = null);

    private sealed partial class SpiderServer
    {
        public List<Opinion> Reviews { get; } =
        [
            new("chapter", "intro", [], "high", "检查章名"),
            new("range", "intro", [0, 2], "medium", "用词一致")
        ];
        public bool DropReview { get; set; }

        private async Task<HttpResponseMessage> ReviewsAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Get) return Json(new { reviews = Reviews });
            var input = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            if (request.Method == HttpMethod.Post)
            {
                var review = new Opinion(Guid.NewGuid().ToString(), input.GetProperty("chapterId").GetString()!,
                    input.GetProperty("paragraphIndices").Deserialize<int[]>()!, input.GetProperty("severity").GetString()!,
                    input.GetProperty("suggestion").GetString()!);
                Reviews.Add(review);
                if (DropReview) throw new HttpRequestException();
                return Json(new { review });
            }
            var index = Reviews.FindIndex(r => r.Id == request.RequestUri!.Segments[^1]);
            Reviews[index] = Reviews[index] with
            {
                Resolution = input.GetProperty("resolution").GetString()!,
                ResolutionNote = input.GetProperty("resolutionNote").GetString()
            };
            return Json(new { ok = true });
        }
    }

    [Fact]
    public async Task ReviewRefreshLinksLostReceiptAndDisplaysBothDirectionsWithoutEditingText()
    {
        using var factory = new ApiFactory("Development", null, translationProvider: new ReviewApiTests.ReviewTestChatClient());
        var server = new SpiderServer { DropReview = true };
        using var client = Client(factory, server);
        var id = await ImportBook(client);
        var task = $"/api/tasks/{id}";
        var run = await Post(client, task + "/review-runs", new { extractionRevision = 1, sourceLanguage = "ja", targetLanguage = "zh-CN" });
        await SpecializedTestApi.Wait(client, id, run.GetProperty("runId").GetGuid(), "review-runs");
        var original = (await Segments(client, id))[0];
        var path = task + "/spider/reviews";
        async Task<JsonElement[]> Read() => (await client.GetFromJsonAsync<JsonElement[]>(path))!;
        var rows = await Read();
        Assert.Equal(3, rows.Length);
        Assert.Contains(rows, r => r.GetProperty("paragraphIndices").GetArrayLength() == 0);
        Assert.Contains(rows, r => r.GetProperty("paragraphIndices").GetArrayLength() == 2);
        var localId = rows.Single(r => r.GetProperty("localId").ValueKind == JsonValueKind.String).GetProperty("localId").GetGuid();
        var input = new { extractionRevision = 1, localId };
        await Error(await client.PostAsJsonAsync(path, input), 502, "spider_unavailable");
        var retry = await Post(client, path, input);
        Assert.Equal("high", retry.GetProperty("severity").GetString());
        Assert.Contains("Use a more precise term.", retry.GetProperty("suggestion").GetString());
        Assert.Equal(3, server.Reviews.Count);
        Assert.Equal(3, (await Read()).Length);
        var decision = new { extractionRevision = 1, remoteId = "range", previous = "open", resolution = "resolved", note = "已核对" };
        await Post(client, task + "/spider/review-resolution", decision);
        Assert.Equal("已核对", server.Reviews[1].ResolutionNote);
        server.Reviews[1] = server.Reviews[1] with { Resolution = "ignored", ResolutionNote = "另保留" };
        await Error(await client.PostAsJsonAsync(task + "/spider/review-resolution", decision), 409, "spider_conflict");
        Assert.Contains(await Read(), r => r.GetProperty("resolutionNote").GetString() == "另保留");
        Assert.Equal(original.GetRawText(), (await Segments(client, id))[0].GetRawText());
        var edited = await Edit(client, id, original, "<x1>隆冬</x1>");
        await Post(client, task + "/spider/segments", new { extractionRevision = 1, items = new[] { edited } });
        var stale = (await Read()).Single(r => r.GetProperty("localId").ValueKind != JsonValueKind.Null);
        Assert.True(stale.GetProperty("stale").GetBoolean());
        await Post(client, task + "/spider/review-resolution", new
        {
            extractionRevision = 1, remoteId = stale.GetProperty("remoteId").GetString(),
            previous = "open", resolution = "accepted", note = "按建议修改并回写"
        });
        Assert.Equal("accepted", server.Reviews.Last().Resolution);
    }
}
