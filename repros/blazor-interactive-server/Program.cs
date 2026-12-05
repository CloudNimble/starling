using CircuitPrototype;
using Microsoft.AspNetCore.Components.Server.Circuits;

var keepAlive = args.Contains("--keep-alive", StringComparer.OrdinalIgnoreCase);

Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Development");
var builder = WebApplication.CreateBuilder(args);
builder.Logging.SetMinimumLevel(LogLevel.Information);
builder.Logging.AddFilter("Microsoft.AspNetCore.Components.Server", LogLevel.Debug);
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.WebHost.UseStaticWebAssets();
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents(options => options.DetailedErrors = true);
builder.Services.AddSingleton<CircuitProbe>();
builder.Services.AddScoped<CircuitHandler, TrackingCircuitHandler>();

var app = builder.Build();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<CircuitPrototype.Components.App>()
    .AddInteractiveServerRenderMode();
app.MapGet("/circuits", (CircuitProbe probe) => Results.Json(probe.Snapshot()));

await app.StartAsync();
var url = app.Urls.First(u => u.StartsWith("http://", StringComparison.OrdinalIgnoreCase));
Console.WriteLine($"HOST {url}");

var probe = app.Services.GetRequiredService<CircuitProbe>();
var projectRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
var artifacts = Path.Combine(projectRoot, "artifacts");
Directory.CreateDirectory(artifacts);

int exit;
try
{
    exit = await StarlingCircuitRun.ExecuteAsync(url, probe, artifacts);
}
catch (Exception ex)
{
    Console.Error.WriteLine($"DRIVER CRASH: {ex}");
    await File.WriteAllTextAsync(Path.Combine(artifacts, "driver-crash.txt"), ex.ToString());
    exit = 2;
}

if (keepAlive)
{
    Console.WriteLine("KEEP-ALIVE: server still listening. Ctrl+C to stop.");
    await app.WaitForShutdownAsync();
}
else
{
    await app.StopAsync();
}

return exit;
