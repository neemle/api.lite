using Neemle.ApiLite;

var builder = WebApplication.CreateSlimBuilder(args);
builder.Services.AddApiLite(o => { o.Title = "qa"; o.Version = "1"; });
var app = builder.Build();
app.MapApiLite();
app.Run();
