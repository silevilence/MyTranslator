using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using MyTranslator.Api.Data;

namespace MyTranslator.Api.Spider;

internal sealed class SpiderException(string code, int status = 422)
    : ApiRequestException(code, "Spider request failed.", status);

internal sealed record RemoteProgress(int Total, int Completed, int Failed);
internal sealed record RemoteTask(string Id, string Name, string ExecutionMode, string SourceLang, string TargetLang, RemoteProgress Progress);
internal sealed record TaskList(RemoteTask[] Tasks);

internal sealed class SpiderClient(IHttpClientFactory factory, IConfiguration configuration, IDataProtectionProvider protection)
{
    public string Origin(string address)
    {
        if (!Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
            || uri.UserInfo.Length != 0 || uri.PathAndQuery != "/" || uri.Fragment.Length != 0)
            throw new SpiderException("spider_invalid_url", 400);
        var origin = uri.GetLeftPart(UriPartial.Authority);
        if (!uri.IsLoopback && !configuration.GetSection("Spider:AllowedOrigins").GetChildren()
                .Any(entry => string.Equals(origin, entry.Value?.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)))
            throw new SpiderException("spider_invalid_url", 400);
        return origin;
    }

    private IDataProtector Protector(SpiderBinding binding) =>
        protection.CreateProtector("MyTranslator.Spider", binding.TaskId.ToString(), binding.ServiceUrl, binding.RemoteId);

    public void SetCredential(SpiderBinding binding, string token) =>
        binding.ProtectedToken = Protector(binding).Protect(token.Trim());

    public async Task<RemoteTask> VerifyAsync(string origin, string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Trim().Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')))
            throw new SpiderException("spider_token_invalid");
        var result = await SendAsync<TaskList>(origin, token.Trim(), "", HttpMethod.Get, null, ct);
        if (result.Tasks is not [{ ExecutionMode: "external", Progress: not null } task])
            throw new SpiderException("spider_forbidden", 403);
        if (string.IsNullOrWhiteSpace(task.Id) || task.Id is "." or ".." || string.IsNullOrWhiteSpace(task.Name)
            || string.IsNullOrWhiteSpace(task.SourceLang) || string.IsNullOrWhiteSpace(task.TargetLang))
            throw new SpiderException("spider_invalid_response", 502);
        return task;
    }

    public Task<T> RequestAsync<T>(SpiderBinding binding, string path, CancellationToken ct, object? body = null, HttpMethod? method = null)
    {
        string token;
        try { token = Protector(binding).Unprotect(binding.ProtectedToken); }
        catch (CryptographicException) { throw new SpiderException("spider_token_invalid"); }
        return SendAsync<T>(Origin(binding.ServiceUrl), token, "/" + Uri.EscapeDataString(binding.RemoteId) + path,
            method ?? (body is null ? HttpMethod.Get : HttpMethod.Post), body, ct);
    }

    private async Task<T> SendAsync<T>(string origin, string token, string path, HttpMethod method, object? body, CancellationToken ct)
    {
        using var client = factory.CreateClient("Spider");
        using var request = new HttpRequestMessage(method, origin + "/api/refined-translations/tasks" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        try
        {
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                throw (int)response.StatusCode switch
                {
                    401 => new SpiderException("spider_token_invalid"),
                    403 => new SpiderException("spider_forbidden", 403),
                    404 => new SpiderException("spider_not_found", 404),
                    409 => new SpiderException("spider_conflict", 409),
                    413 => new SpiderException("spider_batch_too_large", 413),
                    400 or 422 => new SpiderException("spider_invalid_data"),
                    _ => new SpiderException("spider_unavailable", 502)
                };
            return await response.Content.ReadFromJsonAsync<T>(ct) ?? throw new SpiderException("spider_invalid_response", 502);
        }
        catch (JsonException) { throw new SpiderException("spider_invalid_response", 502); }
        catch (HttpRequestException) { throw new SpiderException("spider_unavailable", 502); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new SpiderException("spider_unavailable", 502); }
    }
}
