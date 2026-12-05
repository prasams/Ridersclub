using System.Net;
using System.Text.Json;

namespace RideLedger.Services;

public static class Json
{
    /// <summary>Postgres columns are snake_case; C# properties are PascalCase.</summary>
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };
}

public static class ErrorText
{
    /// <summary>Turns a Supabase error body into a sentence a club admin can act on.</summary>
    public static string From(string body, HttpStatusCode status)
    {
        string? msg = null, code = null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            foreach (var key in new[] { "msg", "message", "error_description", "error" })
                if (root.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String) { msg = v.GetString(); break; }
            if (root.TryGetProperty("code", out var c)) code = c.ToString();
        }
        catch (JsonException) { }

        return code switch
        {
            "23505" => "That already exists (each rider name must be unique).",
            "23503" => "That rider is on a ride, so they can't be removed. Take them off the ride first.",
            "23514" => "Some details are missing or too long. Check the form and try again.",
            "42501" => "You don't have permission to do that.",
            _ when status == HttpStatusCode.Unauthorized => msg ?? "Your session has ended. Sign in again.",
            _ => msg ?? $"The server answered {(int)status}. Try again in a moment.",
        };
    }
}
