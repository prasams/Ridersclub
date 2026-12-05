using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace RideLedger.Services;

/// <summary>Talks to Supabase Auth (GoTrue) over plain HTTP and keeps the session in localStorage.</summary>
public class AuthService(HttpClient http, SupabaseOptions options, IJSRuntime js, NavigationManager nav)
{
    private const string StorageKey = "rideledger.session";
    private readonly SemaphoreSlim refreshLock = new(1, 1);

    public Session? Session { get; private set; }
    public Profile? Profile { get; private set; }
    public bool Initialized { get; private set; }
    /// <summary>True after arriving from a password-reset email link.</summary>
    public bool PasswordRecovery { get; set; }

    public bool SignedIn => Session is not null;
    public bool IsAdmin => Profile?.IsAdmin == true;

    public event Action? Changed;

    public async Task InitializeAsync()
    {
        if (Initialized) return;
        try
        {
            if (!await TryReadRedirectAsync())
            {
                var json = await js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
                if (!string.IsNullOrEmpty(json))
                    Session = JsonSerializer.Deserialize<Session>(json);
            }
            if (Session is not null)
            {
                await GetAccessTokenAsync(); // refreshes if expired
                if (Session is not null) await LoadProfileAsync();
            }
        }
        catch (Exception)
        {
            await ClearAsync();
        }
        Initialized = true;
        Changed?.Invoke();
    }

    /// <summary>Email links (sign-up confirmation, password reset) come back with the session in
    /// the URL fragment: #access_token=...&amp;refresh_token=...&amp;expires_in=...&amp;type=...</summary>
    private async Task<bool> TryReadRedirectAsync()
    {
        var uri = new Uri(nav.Uri);
        if (string.IsNullOrEmpty(uri.Fragment) || !uri.Fragment.Contains("access_token=")) return false;

        var parts = uri.Fragment.TrimStart('#').Split('&')
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2)
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        nav.NavigateTo(uri.GetLeftPart(UriPartial.Path), replace: true); // drop the tokens from the address bar

        if (!parts.TryGetValue("access_token", out var access) || !parts.TryGetValue("refresh_token", out var refresh))
            return false;
        var expiresIn = parts.TryGetValue("expires_in", out var e) && int.TryParse(e, out var s) ? s : 3600;
        PasswordRecovery = parts.GetValueOrDefault("type") == "recovery";

        var user = await SendAsync<GoTrueUser>(HttpMethod.Get, "auth/v1/user", null, access);
        await SaveAsync(new Session(access, refresh, DateTimeOffset.UtcNow.AddSeconds(expiresIn).ToUnixTimeSeconds(), user.Id, user.Email ?? ""));
        return true;
    }

    public async Task SignInAsync(string email, string password)
    {
        var token = await SendAsync<TokenResponse>(HttpMethod.Post, "auth/v1/token?grant_type=password", new { email, password });
        await SaveAsync(token.ToSession());
        await LoadProfileAsync();
        Changed?.Invoke();
    }

    /// <summary>Returns true when the account is ready to use, false when Supabase sent a confirmation email.</summary>
    public async Task<bool> SignUpAsync(string email, string password)
    {
        var url = "auth/v1/signup?redirect_to=" + Uri.EscapeDataString(nav.BaseUri);
        var res = await SendAsync<JsonElement>(HttpMethod.Post, url, new { email, password });
        if (res.TryGetProperty("access_token", out _))
        {
            await SaveAsync(res.Deserialize<TokenResponse>()!.ToSession());
            await LoadProfileAsync();
            Changed?.Invoke();
            return true;
        }
        return false;
    }

    public Task SendPasswordResetAsync(string email) =>
        SendAsync<JsonElement>(HttpMethod.Post, "auth/v1/recover?redirect_to=" + Uri.EscapeDataString(nav.BaseUri), new { email });

    public async Task SetPasswordAsync(string password)
    {
        await SendAsync<JsonElement>(HttpMethod.Put, "auth/v1/user", new { password }, await GetAccessTokenAsync());
        PasswordRecovery = false;
        Changed?.Invoke();
    }

    public async Task SignOutAsync()
    {
        try
        {
            if (Session is not null)
                await SendAsync<JsonElement>(HttpMethod.Post, "auth/v1/logout", null, Session.AccessToken);
        }
        catch (Exception) { /* the token may already be invalid; sign out locally anyway */ }
        await ClearAsync();
        Changed?.Invoke();
    }

    public async Task LoadProfileAsync()
    {
        if (Session is null) { Profile = null; return; }
        var rows = await SendAsync<List<Profile>>(HttpMethod.Get, $"rest/v1/profiles?id=eq.{Session.UserId}&select=*", null, await GetAccessTokenAsync());
        Profile = rows.FirstOrDefault();
        Changed?.Invoke();
    }

    /// <summary>The current access token, refreshed first if it is about to expire.</summary>
    public async Task<string?> GetAccessTokenAsync()
    {
        if (Session is null) return null;
        if (Session.ExpiresAt - DateTimeOffset.UtcNow.ToUnixTimeSeconds() > 60) return Session.AccessToken;

        await refreshLock.WaitAsync();
        try
        {
            if (Session is null) return null;
            if (Session.ExpiresAt - DateTimeOffset.UtcNow.ToUnixTimeSeconds() > 60) return Session.AccessToken;
            try
            {
                var token = await SendAsync<TokenResponse>(HttpMethod.Post, "auth/v1/token?grant_type=refresh_token",
                    new { refresh_token = Session.RefreshToken });
                await SaveAsync(token.ToSession());
                return Session!.AccessToken;
            }
            catch (SupabaseException)
            {
                await ClearAsync();
                Changed?.Invoke();
                return null;
            }
        }
        finally { refreshLock.Release(); }
    }

    private async Task SaveAsync(Session session)
    {
        Session = session;
        await js.InvokeVoidAsync("localStorage.setItem", StorageKey, JsonSerializer.Serialize(session));
    }

    private async Task ClearAsync()
    {
        Session = null;
        Profile = null;
        await js.InvokeVoidAsync("localStorage.removeItem", StorageKey);
    }

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, string? bearer = null)
    {
        using var req = new HttpRequestMessage(method, options.Url.TrimEnd('/') + "/" + path);
        req.Headers.Add("apikey", options.AnonKey);
        if (bearer is not null) req.Headers.Authorization = new("Bearer", bearer);
        if (body is not null) req.Content = JsonContent.Create(body);

        using var res = await http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) throw new SupabaseException(ErrorText.From(text, res.StatusCode));
        return string.IsNullOrWhiteSpace(text) ? default! : JsonSerializer.Deserialize<T>(text, Json.Options)!;
    }

    private record GoTrueUser([property: JsonPropertyName("id")] Guid Id, [property: JsonPropertyName("email")] string? Email);

    private record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("refresh_token")] string RefreshToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn,
        [property: JsonPropertyName("user")] GoTrueUser User)
    {
        public Session ToSession() =>
            new(AccessToken, RefreshToken, DateTimeOffset.UtcNow.AddSeconds(ExpiresIn).ToUnixTimeSeconds(), User.Id, User.Email ?? "");
    }
}

public record Session(string AccessToken, string RefreshToken, long ExpiresAt, Guid UserId, string Email);
