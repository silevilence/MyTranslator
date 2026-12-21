using System.Net.Http.Json;
using System.Text.Json;

namespace MyTranslator.Api.Tests;

public sealed partial class SpiderTests
{
    private sealed partial class SpiderServer
    {
        private HttpResponseMessage SaveTerms(JsonElement input)
        {
            var results = new List<object>();
            foreach (var item in input.GetProperty("items").EnumerateArray())
            {
                var termId = item.GetProperty("termId").GetString();
                var index = Array.FindIndex(Terms, t => t.Id == termId);
                Assert.Equal(Terms[index].Version, item.GetProperty("version").GetString());
                Terms[index] = Terms[index] with { TargetTerm = item.GetProperty("targetTerm").GetString(), Version = "t2" };
                results.Add(new { index = results.Count, termId, status = "saved" });
            }
            return Json(new { results });
        }

        private HttpResponseMessage CheckTerms(JsonElement input)
        {
            Assert.Equal("二", input.GetProperty("chapterId").GetString());
            Assert.Equal(0, input.GetProperty("paragraphIndex").GetInt32());
            var draft = input.TryGetProperty("draft", out var d) ? d.GetString() : Chapters[1].Paragraphs[0].TranslatedText;
            var result = draft == "雪花" ? "found" : "not_found";
            return Json(new { matches = new[] { new { termId = "a", sourceTerm = "雪", targetTerm = "雪花", result } } });
        }
    }

    [Fact]
    public async Task OnlyMissingConfirmedTermsAreWrittenAndDraftCheckIsReadOnly()
    {
        var server = new SpiderServer();
        using var factory = new ApiFactory();
        using var client = Client(factory, server);
        var id = await ImportBook(client);
        var path = $"/api/tasks/{id}/spider";
        var result = await Post(client, path + "/term-translations", new
        {
            items = new[]
            {
                new { termId = "a", version = "old", targetTerm = "雪白" },
                new { termId = "b", version = "t1", targetTerm = "樱花" },
                new { termId = "c", version = "t1", targetTerm = "晨曦" }
            }
        });
        Assert.Equal(new[] { "conflict", "saved", "invalid" },
            result.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("status").GetString()));
        Assert.Equal("confirmed", server.Terms[1].Status);
        Assert.Equal("樱花", server.Terms[1].TargetTerm);
        Assert.Equal("早晨", server.Terms[2].TargetTerm);
        var reference = await client.GetFromJsonAsync<JsonElement>($"/api/tasks/{id}/reference");
        var glossary = reference.GetProperty("glossaryId").GetGuid();
        Assert.Equal(2, (await client.GetFromJsonAsync<JsonElement>($"/api/terms?glossaryId={glossary}")).GetProperty("items").GetArrayLength());
        var rows = await Segments(client, id);
        var check = new { segmentId = rows[2].GetProperty("id").GetGuid(), version = 1, extractionRevision = 1, draft = (string?)"雪花" };
        var preview = await Post(client, path + "/term-check", check);
        Assert.Equal("found", preview.GetProperty("matches")[0].GetProperty("result").GetString());
        var saved = await Post(client, path + "/term-check", check with { draft = (string?)null });
        Assert.Equal("not_found", saved.GetProperty("matches")[0].GetProperty("result").GetString());
        Assert.Null(server.Chapters[1].Paragraphs[0].TranslatedText);
        Assert.Equal(rows[2].GetRawText(), (await Segments(client, id))[2].GetRawText());
    }
}
