// APIL-224: the trivial server that shows the bench itself works. No package beyond the shared framework.
var app = WebApplication.CreateSlimBuilder(args).Build();
app.MapGet("/ping", () => "pung");
app.Run();
