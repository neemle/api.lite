using System.Text.Json.Serialization;
using Neemle.ApiLite;
using Neemle.ApiLite.Validation;
using Neemle.JsonLite;
using Peers;

#if TWIN
namespace Peers
{
    public static class Early { public const int N = 3; }
    public static class Texts { public const string A = "a"; public const int N = 3; public const int Zero = 0; }
    public static class Options { public const int N = 12; }
    public static class React { public const int N = 3; }
}
#endif

namespace Wire
{
    public sealed record Row(int A);
    public static class RowView { public static string Render(Row row) => ""; }
    public sealed class WireNameAttribute(string name) : Attribute { public string Name { get; } = name; }
    [McpToolHost] public partial class Host : McpHost;
#if CASE_P1 || CASE_P2 || CASE_ZERO
    public sealed class Ping { [McpTool("t.ping", Description = "d", Mask = "m", View = typeof(RowView))] public Task<Outcome<Row>> Run(string id) => throw new NotImplementedException(); }
#endif

#if CASE_P1
    [ApiController] public sealed class Things
    {
        [Get("g")] public Task<Outcome<Row>> Read([ApiParam("t", MaxLength = Texts.N)] string tag) => throw new NotImplementedException();
    }
#elif CASE_P2
    [ApiController] public sealed class Things
    {
        [Get("g")] public Task<Outcome<Row>> Read([ApiParam("t", Values = new[] { Texts.A })] string tag) => throw new NotImplementedException();
    }
#elif CASE_ZERO
    [ApiController] public sealed class Things
    {
        [Get("g")] public Task<Outcome<Row>> Read([ApiParam("t", MinLength = Texts.Zero)] string tag) => throw new NotImplementedException();
    }
#else
#if CASE_P3
    public sealed record Put(int N = Texts.N, string Tag = "t");
#elif CASE_EARLY
    public sealed record Put(int N = Early.N, string Tag = "t");
#elif CASE_P4
    public enum Color { Red = Texts.N, Green, Blue = 10 }
    public sealed record Put([property: OneOf(typeof(Color))] string C);
#elif CASE_P5
    public sealed record Put([property: WireName(Texts.A)] string Tag);
#elif CASE_ADD
    public partial class Grown { public string Name { get; set; } = ""; }
#if TWIN
    public partial class Grown { public string Extra { get; set; } = ""; }
#endif
    public sealed record Put(Grown G);
#elif CASE_UNUSED
    public sealed record Money(decimal V);
    [JsonConverter(typeof(MoneyConverter))] public sealed class Unused { public Money? M { get; set; } }
    [JsonDerivedType((typeof(Sub)), "s")] public class Shape { } public sealed class Sub : Shape { }
    public sealed record Put(string Tag);
#elif CASE_P7
    public sealed record Put([property: MaxLength(Texts.N)] string Tag, [property: ApiParam("t", MinLength = Texts.N, Values = new[] { "x", Texts.A })] string Other);
    public sealed class Frag { [McpSchemaConst(Texts.A)] public string Kind => "a"; }
#elif CASE_OPT
    public sealed record Put([property: MaxLength(Options.N)] string Tag);
#elif CASE_REACT
    public sealed record Put([property: MaxLength(React.N)] string Tag);
#elif CASE_OSC
    public sealed class Oscillates { }
    public sealed record Put([property: MaxLength(Osc.N)] string Tag);
#elif CASE_P6
    public sealed class Frag { [McpSchemaConst("b")] public string Kind => Texts.A; }
    public sealed record Put(string Tag);
#else
    public sealed record Put(string Tag);
#endif
    [ApiController] public sealed class Things
    {
        [Post("x")] public Task<Outcome<Row>> Save(Put put) => throw new NotImplementedException();
    }
#if CASE_ADD
    public sealed class Ping { [McpTool("t.ping", Description = "d", Mask = "m", View = typeof(RowView))] public Task<Outcome<Row>> Run(string id) => throw new NotImplementedException(); }
#else
    public sealed class Tools
    {
        [McpTool("t.run", Description = "d", Mask = "m", View = typeof(RowView))]
        public Task<Outcome<Row>> Save(Put put) => throw new NotImplementedException();
    }
#endif
#endif
}
