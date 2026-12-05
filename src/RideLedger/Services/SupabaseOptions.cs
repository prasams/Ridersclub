namespace RideLedger.Services;

/// <summary>Values from wwwroot/appsettings.json. The anon/publishable key is meant to be public;
/// row-level security in the database is what protects the data. Never put the service-role
/// (secret) key here.</summary>
public class SupabaseOptions
{
    public string Url { get; set; } = "";
    public string AnonKey { get; set; } = "";
}

public class SupabaseException(string message) : Exception(message);
