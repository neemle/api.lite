using Neemle.ApiLite;
using PhoneDemo;

var check = args.Contains("--check");
var builder = WebApplication.CreateSlimBuilder(args);
if (check) builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Logging.ClearProviders();
builder.Services.AddApiLite();

await using var app = builder.Build();
app.MapApiLite();
if (!check)
{
    await app.RunAsync();
    return 0;
}

await app.StartAsync();
var ok = await PhoneCheck.RunAsync(app.Urls.First());
await app.StopAsync();
Console.WriteLine(ok ? "demo ok" : "demo FAILED");
return ok ? 0 : 1;
