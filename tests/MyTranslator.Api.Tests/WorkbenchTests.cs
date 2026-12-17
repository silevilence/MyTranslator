using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace MyTranslator.Api.Tests;

public sealed class WorkbenchTests
{
    [Theory]
    [InlineData("Pay $50", "支付 5 美元", true)]
    [InlineData("Pay $50", "支付 50 欧元", true)]
    [InlineData("Pay $1,250.00", "支付 １２５０ 美元", false)]
    [InlineData("25%", "25", true)]
    [InlineData("2 kg", "2000 克", false)]
    [InlineData("2.5 km", "2500 米", false)]
    [InlineData("1.250,25 €", "1250.25 欧元", false)]
    public void 数量差异只供人工核对(string source, string target, bool expected)
    {
        var check = new MyTranslator.Api.Rules.QuantityCheck();
        Assert.Equal(expected, check.Differs(source, target, "[]"));
    }

    [Fact]
    public async Task 未审核和缺译分开统计()
    {
        using var factory = new ApiFactory();
        using var client = RuleCheckTests.CreateClient(factory);
        var task = await RuleCheckTests.ImportAsync(client, "Pay $50");
        var response = await client.PostAsJsonAsync($"/api/tasks/{task}/checks", new { extractionRevision = 1 });
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("not_run", result.GetProperty("coverage").GetProperty("review").GetProperty("status").GetString());
        Assert.Equal(1, result.GetProperty("itemCount").GetInt32());
        Assert.Equal(1, result.GetProperty("counts").GetProperty("missing").GetInt32());
    }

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
