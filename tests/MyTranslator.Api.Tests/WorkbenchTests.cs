using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace MyTranslator.Api.Tests;

public sealed class WorkbenchTests
{
    [Fact]
    public async Task 组合定位直接返回第二百零一段的上下文()
    {
        using var factory = new ApiFactory();
        using var client = RuleCheckTests.CreateClient(factory);
        var task = await RuleCheckTests.ImportAsync(client, string.Join("\n\n", Enumerable.Range(1, 245).Select(i => $"Line {i}")));
        var url = $"/api/tasks/{task}/locate";
        var response = await client.PostAsJsonAsync(url, new { extractionRevision = 1, source = "line 201", status = "unconfirmed" });
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, result.GetProperty("matchCount").GetInt32());
        Assert.Equal(201, result.GetProperty("order").GetInt32());
        Assert.Equal(191, result.GetProperty("items")[0].GetProperty("order").GetInt32());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(url, new { extractionRevision = 2 })).StatusCode);
    }
}
