using System.Net.Http.Json;
using System.Text.Json;

namespace RideLedger.Services;

/// <summary>Minimal PostgREST client. Every request carries the signed-in user's token, so the
/// database's row-level security decides what comes back.</summary>
public class Db(HttpClient http, SupabaseOptions options, AuthService auth)
{
    public Task<List<T>> GetAsync<T>(string table, string query) =>
        SendAsync<List<T>>(HttpMethod.Get, $"rest/v1/{table}?{query}", null);

    public async Task<T> InsertAsync<T>(string table, object row) =>
        (await SendAsync<List<T>>(HttpMethod.Post, $"rest/v1/{table}", row, "return=representation"))[0];

    public Task UpdateAsync(string table, Guid id, object changes) =>
        SendAsync<JsonElement>(HttpMethod.Patch, $"rest/v1/{table}?id=eq.{id}", changes, "return=minimal");

    public Task DeleteAsync(string table, Guid id) =>
        SendAsync<JsonElement>(HttpMethod.Delete, $"rest/v1/{table}?id=eq.{id}", null, "return=minimal");

    public Task<T> RpcAsync<T>(string function, object args) =>
        SendAsync<T>(HttpMethod.Post, $"rest/v1/rpc/{function}", args);

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, string? prefer = null)
    {
        var token = await auth.GetAccessTokenAsync() ?? throw new SupabaseException("Your session has ended. Sign in again.");
        using var req = new HttpRequestMessage(method, options.Url.TrimEnd('/') + "/" + path);
        req.Headers.Add("apikey", options.AnonKey);
        req.Headers.Authorization = new("Bearer", token);
        if (prefer is not null) req.Headers.Add("Prefer", prefer);
        if (body is not null) req.Content = JsonContent.Create(body, options: Json.Options);

        using var res = await http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) throw new SupabaseException(ErrorText.From(text, res.StatusCode));
        return string.IsNullOrWhiteSpace(text) ? default! : JsonSerializer.Deserialize<T>(text, Json.Options)!;
    }
}
