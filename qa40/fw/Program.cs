using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Neemle.ApiLite;
using Neemle.ApiLite.Validation;

var builder = WebApplication.CreateSlimBuilder(args);
var app = builder.Build();
app.MapGet("/plain/{id}", (int id) => Results.Ok(id));
app.Run();

namespace Wire
{
    public sealed record Row(int A);
    public sealed record Put([property: MaxLength(3)] string Tag);

    [JsonSerializable(typeof(Row))]
    [JsonSerializable(typeof(Put))]
    public partial class Ctx : JsonSerializerContext;

    public static partial class Gen
    {
        [GeneratedRegex("^a+$")]
        public static partial Regex As();

        [LoggerMessage(Level = LogLevel.Information, Message = "hello {Name}")]
        public static partial void Hello(ILogger logger, string name);
    }

    [ApiController] public sealed class Things
    {
        [Post("x")] public Task<Outcome<Row>> Save(Put put) => throw new NotImplementedException();
    }
}
