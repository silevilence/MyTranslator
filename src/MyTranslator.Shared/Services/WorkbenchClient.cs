using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using MyTranslator.Shared.Models;

namespace MyTranslator.Shared.Services;

public sealed record SegmentWindow(int ExtractionRevision, int TotalCount, int MatchCount, int Position,
    int? Order, IReadOnlyList<Segment> Items);

public sealed class WorkbenchClient(ApiClient api, IConfiguration config)
{
    public async Task DeleteEntryAsync(Guid id)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"{config["Api:BaseUrl"]}/api/tm/entries/{id}");
        using var response = await api.SendAsync(request);
        if (!response.IsSuccessStatusCode) throw await ApiErrorException.FromResponseAsync(response);
    }

    public async Task<T> RequestAsync<T>(string path, object? data = null, CancellationToken ct = default, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? (data is null ? HttpMethod.Get : HttpMethod.Post),
            $"{config["Api:BaseUrl"]}/api/{path}");
        if (data is not null) request.Content = JsonContent.Create(data);
        using var response = await api.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) throw await ApiErrorException.FromResponseAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<T>(ct))!;
    }
}
