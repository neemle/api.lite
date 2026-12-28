// APIL-224: the trivial server that shows the bench itself works. No package beyond the shared framework.
var app = WebApplication.CreateSlimBuilder(args).Build();
app.MapGet("/ping", () => "pong");
// APIL-224 AC2: planted trim warning (IL2026), shown once and removed by the next commit.
app.MapGet("/planted", () => System.Reflection.Assembly.GetExecutingAssembly().GetTypes().Length);
app.Run();
