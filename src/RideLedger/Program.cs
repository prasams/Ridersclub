using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using RideLedger;
using RideLedger.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

var supabase = builder.Configuration.GetSection("Supabase").Get<SupabaseOptions>() ?? new();
if (string.IsNullOrWhiteSpace(supabase.Url) || string.IsNullOrWhiteSpace(supabase.AnonKey))
    throw new InvalidOperationException("Set Supabase:Url and Supabase:AnonKey in wwwroot/appsettings.json.");

builder.Services.AddSingleton(supabase);
builder.Services.AddScoped(_ => new HttpClient());
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<Db>();

await builder.Build().RunAsync();
