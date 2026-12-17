using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace MyTranslator.Api.Tests;

public sealed class WorkbenchTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task 资料交换先预览再写入且不覆盖(bool terms)
    {
        using var factory = new ApiFactory();
        using var client = RuleCheckTests.CreateClient(factory);
        Guid? glossaryId = terms ? MyTranslator.Api.Data.Glossary.DefaultId : null;
        async Task<JsonElement> Exchange(string? content, bool apply = false)
        {
            var response = await client.PostAsJsonAsync("/api/exchange", new { sourceLanguage = "en", targetLanguage = "zh", glossaryId, content, apply });
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }

        string[] words = ["打开", "打开", "开启"];
        var data = terms ? JsonSerializer.Serialize(words.Select(targetTerm => new
            { sourceTerm = "Open", targetTerm, sourceLanguage = "en", targetLanguage = "zh" }))
            : "<tmx><body>" + string.Concat(words.Select(x => $"<tu><tuv xml:lang='en'><seg>Open</seg></tuv><tuv xml:lang='zh'><seg>{x}</seg></tuv></tu>")) + "</body></tmx>";
        var preview = await Exchange(data);
        Assert.Equal(0, preview.GetProperty("created").GetInt32());
        Assert.Equal(["ready", "duplicate", "conflict"], preview.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("status").GetString()));
        Assert.Equal(1, (await Exchange(data, true)).GetProperty("created").GetInt32());
        if (!terms)
        {
            foreach (var phrase in new[] { "Ope", "打开" })
            {
                var page = await client.GetFromJsonAsync<JsonElement>($"/api/tm/entries?sourceLanguage=en&targetLanguage=zh&phrase=true&query={phrase}");
                Assert.Single(page.GetProperty("items").EnumerateArray());
            }
        }
        var exported = (await Exchange(null)).GetProperty("content").GetString();
        var roundTrip = await Exchange(exported, true);
        Assert.Equal("打开", roundTrip.GetProperty("items")[0].GetProperty("target").GetString());
        Assert.Equal(1, roundTrip.GetProperty("skipped").GetInt32());
        Assert.Equal(0, roundTrip.GetProperty("created").GetInt32());
    }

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
    public async Task 跨设备位置须匹配修订和上次读取的版本()
    {
        using var factory = new ApiFactory();
        using var client = RuleCheckTests.CreateClient(factory);
        var id = await RuleCheckTests.ImportAsync(client, "A\n\nB");
        var url = $"/api/tasks/{id}/position";
        var get = url + "?extractionRevision=1";
        Assert.Equal(JsonValueKind.Null, (await client.GetFromJsonAsync<JsonElement>(get)).GetProperty("position").ValueKind);
        var save = new { extractionRevision = 1, version = 0, order = 2, sourceLanguage = "en", targetLanguage = "zh" };
        (await client.PutAsJsonAsync(url, save)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(url, save)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.GetAsync(url + "?extractionRevision=2")).StatusCode);
        Assert.Equal(2, (await client.GetFromJsonAsync<JsonElement>(get)).GetProperty("position").GetProperty("order").GetInt32());
    }

    [Fact]
    public async Task 重复句同步校验全部目标版本()
    {
        using var factory = new ApiFactory();
        using var client = RuleCheckTests.CreateClient(factory);
        var id = await RuleCheckTests.ImportAsync(client, "Open\n\nOpen");
        var rows = (await client.GetFromJsonAsync<JsonElement>($"/api/tasks/{id}/segments")).GetProperty("items");
        var first = rows[0].GetProperty("id").GetGuid();
        var second = rows[1].GetProperty("id").GetGuid();
        var saved = await client.PutAsJsonAsync($"/api/tasks/{id}/segments/{first}", new
        { extractionRevision = 1, version = 1, targetText = "打开", confirmationStatus = "translated" });
        saved.EnsureSuccessStatusCode();
        var request = new { extractionRevision = 1, source = new { segmentId = first, version = 2 },
            items = new[] { new { segmentId = second, version = 1 } } };
        var url = $"/api/tasks/{id}/synchronize";
        (await client.PostAsJsonAsync(url, request)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(url, request)).StatusCode);
        Assert.Equal("打开\n\n打开", await client.GetStringAsync($"/api/tasks/{id}/result"));
    }

    [Fact]
    public async Task 当前段核对与导出前数量差异一致()
    {
        using var factory = new ApiFactory();
        using var client = RuleCheckTests.CreateClient(factory);
        var task = await RuleCheckTests.ImportAsync(client, "Pay $50");
        var path = $"/api/tasks/{task}";
        var segment = (await client.GetFromJsonAsync<JsonElement>($"{path}/segments")).GetProperty("items")[0].GetProperty("id").GetGuid();
        var url = $"{path}/segments/{segment}";
        (await client.PutAsJsonAsync(url, new { extractionRevision = 1, version = 1, targetText = "支付 5 美元", confirmationStatus = "translated" })).EnsureSuccessStatusCode();
        var history = await client.GetFromJsonAsync<JsonElement>($"{url}/history?extractionRevision=1");
        Assert.True(history.GetProperty("quantityDiffers").GetBoolean());
        var check = await client.PostAsJsonAsync($"{path}/checks", new { extractionRevision = 1 });
        Assert.Equal(1, (await check.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("counts").GetProperty("quantity").GetInt32());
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
