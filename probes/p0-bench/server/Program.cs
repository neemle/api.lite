// APIL-224: the trivial server that shows the bench itself works. No package beyond the shared framework.
var builder = WebApplication.CreateSlimBuilder(args);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
var app = builder.Build();
app.MapGet("/ping", () => "pong");
app.Run();
