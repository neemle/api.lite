namespace Neemle.ApiLite.Tests;

internal static class SweepRest
{
    internal static readonly (string Name, string Type)[] Kinds =
    [
        ("guid", "System.Guid"), ("bool", "bool"), ("int", "int"), ("long", "long"), ("double", "double"),
        ("float", "float"), ("decimal", "decimal"), ("datetime", "System.DateTime"), ("dateonly", "System.DateOnly"),
    ];

    internal const string Counter = """
        namespace Sweep
        {
            public static partial class Ran
            {
                public static int Times;

                public static Task<IResult> Saw()
                {
                    Times++;
                    return Task.FromResult(Results.Text("ran"));
                }
            }
        }

        """;

    internal const string Part = "public sealed record Part([property: Required] string Label);";

    private static readonly string Typed = string.Concat(Kinds.Select(k => $$"""

                [Get("rr/{{k.Name}}/{v}")] public Task<IResult> R{{k.Name}}({{k.Type}} v) => Ran.Saw();
                [Get("rn/{{k.Name}}/{v}")] public Task<IResult> N{{k.Name}}({{k.Type}}? v) => Ran.Saw();
                [Get("qr/{{k.Name}}")] public Task<IResult> Qr{{k.Name}}({{k.Type}} v) => Ran.Saw();
                [Get("qn/{{k.Name}}")] public Task<IResult> Qn{{k.Name}}({{k.Type}}? v) => Ran.Saw();
        """));

    internal static readonly string Source = """
        using System;
        using System.Collections.Generic;
        using System.Text.Json;
        using System.Text.Json.Serialization.Metadata;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        """ + Counter + """
        namespace Sweep
        {
            public static partial class Ran
            {
                public static Task<Outcome<T>> Of<T>(T value)
                {
                    Times++;
                    return Task.FromResult(Outcome<T>.Ok(value));
                }
            }

        """ + Part + """

            public sealed class Doc
            {
                public string Name { get; set; } = "";
                public Guid Owner { get; set; } = Guid.Empty;
                public DateOnly Due { get; set; } = DateOnly.MinValue;
                public DateTimeOffset At { get; set; } = DateTimeOffset.MinValue;
                public int Count { get; set; } = 0;
                public double Wide { get; set; } = 0;
                public float Narrow { get; set; } = 0;
                public double? MaybeWide { get; set; }
                public float? MaybeNarrow { get; set; }
                public List<double> Wides { get; set; } = new();
                public List<float> Narrows { get; set; } = new();
                public Dictionary<string, double> ByWide { get; set; } = new();
                public Dictionary<string, float> ByNarrow { get; set; } = new();
                public JsonElement Loose { get; set; }
                public object? Any { get; set; }
                public Part Part { get; set; } = new("a");
                [Valid] public List<Part>? Parts { get; set; }
                [McpConfiguredMap] public IReadOnlyDictionary<string, object?>? Fields { get; set; }
            }

            public sealed class SweepJson : Neemle.ApiLite.Tests.ReflectiveJsonContext
            {
                public static SweepJson Default { get; } = new();

                public JsonTypeInfo<Doc> Doc => Info<Doc>();

                public JsonTypeInfo<Part> Part => Info<Part>();
            }

            [ApiController("sweep")]
            public sealed class SweepController
            {
                [Post("doc")] public Task<Outcome<Doc>> Echo(Doc body) => Ran.Of(body);

                [Get("items/{id}")] public Task<IResult> Read(Guid id) => Find(id);

                [Put("items/{id}")] public Task<IResult> Replace(Guid id, Part body) => Find(id);

                [Authorize] [Delete("items/{id}")] public Task<IResult> Remove(Guid id) => Find(id);

                [Get("many")]
                public Task<IResult> Many(
                    string? s, double? d, decimal? m, int? i, Guid? g, bool? b, IReadOnlyList<string> tags) => Ran.Saw();

                [Get("one")] public Task<IResult> One(string s, double d) => Ran.Saw();

                private static Task<IResult> Find(Guid id) =>
                    id == Guid.Empty
                        ? Ran.Saw()
                        : Task.FromResult(Results.Json(
                            new Dictionary<string, string> { ["error"] = "Item not found" }, statusCode: 404));

        """ + Typed + """

            }
        }
        """;
}
