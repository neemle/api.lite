using Neemle.ApiLite;

var builder = WebApplication.CreateSlimBuilder(args);
builder.Services.AddApiLite(o =>
{
    o.Title = "aot pattern probe";
    o.Version = "0.1.0";
    o.McpServerName = "apilite-aot-pattern-probe";
});

var app = builder.Build();
app.MapApiLite();
app.Run();
