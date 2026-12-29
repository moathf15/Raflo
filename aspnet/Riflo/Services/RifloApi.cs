using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Riflo.Api.Services;

namespace Riflo.Services;

/// <summary>What the API answered: the status, the data, and its message key or form errors when it refused.</summary>
public sealed class ApiResult<T>
{
    public HttpStatusCode Status { get; init; }
    public T? Data { get; init; }
    /// <summary>A text key (err.*, msg.*) the site shows in the visitor's language.</summary>
    public string? Message { get; init; }
    /// <summary>Field name → text key, for forms.</summary>
    public Dictionary<string, string> Errors { get; init; } = new();
    public JsonElement Body { get; init; }
    public bool Ok => (int)Status is >= 200 and < 300;
}

/// <summary>
/// The site's way to its data: every page asks the API (api/...) of this same project over HTTP.
/// The visitor's login token (kept in the site's cookie) is sent as "Authorization: Bearer", and the
/// visitor's language as X-Riflo-Lang. The site never opens the database itself.
/// </summary>
public class RifloApi(IHttpClientFactory factory, IHttpContextAccessor http, RequestText text)
{
    public const string ClientName = "RifloAPI";
    public const string TokenClaim = "token";
    public const string LangHeader = "X-Riflo-Lang";

    /// <summary>A key to send as the guest's instead of the one in this phone's cookie (the personal link being opened).</summary>
    public string? GuestKeyOverride { get; set; }

    private HttpClient Client(string? token = null)
    {
        HttpClient client = factory.CreateClient(ClientName);
        token ??= http.HttpContext?.User.FindFirst(TokenClaim)?.Value;
        if (!string.IsNullOrEmpty(token)) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        // a guest (no account): the key kept in this phone's cookie, sent only when there is no account token
        else if ((GuestKeyOverride ?? http.HttpContext?.Request.Cookies[GuestAccess.CookieName]) is { Length: > 0 } guest && GuestAccess.LooksValid(guest))
            client.DefaultRequestHeaders.Add(GuestAccess.Header, guest);
        client.DefaultRequestHeaders.Add(LangHeader, text.Lang);
        return client;
    }

    public Task<ApiResult<T>> GetAsync<T>(string url, string? token = null) => SendAsync<T>(c => c.GetAsync(url), token);

    public Task<ApiResult<T>> PostAsync<T>(string url, object? body = null, string? token = null) =>
        SendAsync<T>(c => c.PostAsync(url, JsonContent.Create(body ?? new { }, options: ApiJson.Options)), token);

    public Task<ApiResult<JsonElement>> PostAsync(string url, object? body = null, string? token = null) => PostAsync<JsonElement>(url, body, token);

    /// <summary>A file the API makes (CSV, picture): passed on as it is.</summary>
    public async Task<(HttpStatusCode Status, byte[] Bytes, string ContentType, string? FileName)> FileAsync(string url)
    {
        using HttpResponseMessage r = await Client().GetAsync(url);
        byte[] bytes = await r.Content.ReadAsByteArrayAsync();
        return (r.StatusCode, bytes, r.Content.Headers.ContentType?.ToString() ?? "application/octet-stream",
            r.Content.Headers.ContentDisposition?.FileNameStar ?? r.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
    }

    private async Task<ApiResult<T>> SendAsync<T>(Func<HttpClient, Task<HttpResponseMessage>> send, string? token)
    {
        using HttpResponseMessage r = await send(Client(token));
        string raw = await r.Content.ReadAsStringAsync();
        JsonElement body = default;
        if (raw.Length > 0 && (r.Content.Headers.ContentType?.MediaType?.Contains("json") ?? false))
        {
            using var doc = JsonDocument.Parse(raw);
            body = doc.RootElement.Clone();
        }
        if (!r.IsSuccessStatusCode)
        {
            var errors = new Dictionary<string, string>();
            string? message = null;
            if (body.ValueKind == JsonValueKind.Object)
            {
                if (body.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String) message = m.GetString();
                if (body.TryGetProperty("errors", out var e) && e.ValueKind == JsonValueKind.Object)
                    foreach (var p in e.EnumerateObject())
                        errors[p.Name] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()! :
                            p.Value.ValueKind == JsonValueKind.Array && p.Value.GetArrayLength() > 0 ? p.Value[0].GetString() ?? "" : "";
            }
            return new ApiResult<T> { Status = r.StatusCode, Message = message, Errors = errors, Body = body };
        }
        T? data = default;
        if (raw.Length > 0 && typeof(T) != typeof(JsonElement)) data = JsonSerializer.Deserialize<T>(raw, ApiJson.Options);
        else if (typeof(T) == typeof(JsonElement)) data = (T)(object)body;
        return new ApiResult<T> { Status = r.StatusCode, Data = data, Body = body };
    }
}
