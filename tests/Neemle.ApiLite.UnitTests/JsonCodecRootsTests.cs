using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): where JsonCodecGenerator finds the types it writes a codec for, beyond the REST
// bodies: the type argument of every JsonLiteResult<T> the source names, and the class a typed Structured method of an
// MCP tool returns; and what it does with a JSON mode that names no path. The finders are called on the compilation.
[Trait("Layer", "Unit")]
public sealed class JsonCodecRootsTests
{
    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        namespace J
        {
            public sealed class Row { public string? Name { get; set; } }
            public sealed class Other { public int N { get; set; } }
            public struct Plain { public int N; }
            public class Views
            {
                public static Row? Structured(int n) => null;
                public static string Text(int n) => "";
                public static Plain Bad(int n) => default;
                public Row Instance(int n) => new();
            }
            public sealed class Host
            {
                [McpTool("a", View = typeof(Views), Structured = "Structured")] public Task A() => Task.CompletedTask;
                [McpTool("e", View = typeof(Views), Structured = "  Structured  ")]
                public Task E() => Task.CompletedTask;
                [McpTool("b", Structured = "Structured")] public Task B() => Task.CompletedTask;
                [McpTool("c", View = typeof(Views))] public Task C() => Task.CompletedTask;
                [McpTool("d1", View = typeof(Views), Structured = "Text")] public Task D1() => Task.CompletedTask;
                [McpTool("d2", View = typeof(Views), Structured = "Bad")] public Task D2() => Task.CompletedTask;
                [McpTool("d3", View = typeof(Views), Structured = "Instance")] public Task D3() => Task.CompletedTask;
                [McpTool("d4", View = typeof(Views), Structured = "Nothing")] public Task D4() => Task.CompletedTask;
                public sealed class Nested
                {
                    [McpTool("n", View = typeof(Views), Structured = "Structured")]
                    public Task N() => Task.CompletedTask;
                }
            }
            namespace Deeper
            {
                public sealed class Tool
                {
                    [McpTool("i", View = typeof(Views), Structured = "Structured")]
                    public Task I() => Task.CompletedTask;
                }
            }
        }
        """;

    private const string Results = """
        using System.Collections.Generic;
        using Neemle.ApiLite;
        namespace R
        {
            public sealed class Row { }
            public sealed class Other { }
            public sealed class Third { }
            public sealed class Box<T> { }
        }
        namespace Elsewhere { public sealed class JsonLiteResult<T> { public JsonLiteResult(T value) { } } }
        namespace R.Uses
        {
            public sealed class Uses<T>
            {
                public object Named = new Elsewhere.JsonLiteResult<Row>(new Row());
                public JsonLiteResult<Row> Field = null!;
                public JsonLiteResult<Box<Other>>? Boxed;
                public JsonLiteResult<Third[]> Array = null!;
                public JsonLiteResult<T> Open = null!;
                public JsonLiteResult<T[]> OpenArray = null!;
                public JsonLiteResult<List<T>> OpenInside = null!;
                public JsonLiteResult<Missing> Unknown = null!;
                public JsonLiteResult<dynamic> Dynamic = null!;
                public JsonLiteResult<Row> Implicit() { JsonLiteResult<Row> r = new(Row()); return r; }
                private static Row Row() => new();
            }
            public sealed class Plain { public string Text = "JsonLiteResult"; public Box<Row> NotResult = new(); }
        }
        """;

    private static readonly GeneratorCompileHarness.Uncompilable OpenResult = new(
        "one result of the fixture names a type that does not resolve",
        "CS0246 The type or namespace name 'Missing' could not be found");

    private static CSharpCompilation Compile(string source) => GeneratorCompileHarness.Compile(
        "JsonRoots", source, GeneratorCompileHarness.ShippedReferences(),
        doesNotCompile: source == Results ? OpenResult : null);

    [Fact(DisplayName = "the class a typed Structured method returns is a root, found through a trimmed name, a "
                        + "nested type and a nested namespace; a string, a value type, an instance method, a "
                        + "missing method, a missing view and a missing name are not")]
    public void Structured_roots_are_the_classes_the_views_return()
    {
        var roots = JsonCodecGenerator.StructuredRoots(Compile(Source).Assembly.GlobalNamespace, default).ToArray();

        Assert.Equal(4, roots.Length);
        Assert.All(roots, r => Assert.Equal("J.Row", r.ToDisplayString()));
    }

    [Fact(DisplayName = "the type argument of a JsonLiteResult<T> the source names is a root, however the source "
                        + "names it, and an open type, an unresolved one and another type of the name are not")]
    public void Result_roots_are_the_types_of_the_results()
    {
        var roots = JsonCodecGenerator.ResultRoots(Compile(Results), default)
            .Select(t => t.ToDisplayString()).Distinct().Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(["R.Box<R.Other>", "R.Row", "R.Third[]", "dynamic"], roots);
    }

    private const string Library = """
        using Neemle.ApiLite;
        namespace Lib
        {
            public sealed class Remote { }
            public static class RemoteView { public static Remote? Structured(int n) => null; }
            public sealed class RemoteTool
            {
                [McpTool("remote", View = typeof(RemoteView), Structured = "Structured")]
                public void Go() { }
            }
        }
        """;

    private const string Hosted = """
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        namespace K
        {
            public sealed class Body { public string? Name { get; set; } }
            public sealed class Item { public int N { get; set; } }
            public sealed class Summary { }
            public static class Views { public static Summary? Structured(Item i) => null; }
            public interface IPlain { }
            [ApiController("rows")]
            public sealed class RowsController
            {
                [Post("go")]
                [McpTool("go", View = typeof(Views), Structured = "Structured")]
                public Task<Outcome<Item>> Go(Body body) => throw new System.NotImplementedException();
            }
            namespace Hosts { [McpToolHost] public partial class Host : McpHost; }
        }
        """;

    private static CSharpCompilation WithLibrary(string source)
    {
        return GeneratorCompileHarness.Compile(
            "Consumer", source,
            [.. GeneratorCompileHarness.ShippedReferences(), GeneratorCompileHarness.ImageReference(Compile(Library))]);
    }

    private static string[] Names(CSharpCompilation compilation) =>
        [.. JsonCodecGenerator.Roots(compilation, ApiLiteBindings.Default, [], default)
            .Select(t => t.ToDisplayString())];

    [Fact(DisplayName = "the roots are the bodies and results of the controllers and the structured classes of the "
                        + "tools, in the order of their names; a host reads the tools of the assemblies it references "
                        + "too, and an assembly with no host does not")]
    public void Roots_follow_the_controllers_and_the_hosts()
    {
        var hosted = Names(WithLibrary(Hosted));
        var unhosted = Names(WithLibrary(Hosted.Replace("[McpToolHost]", "")));

        Assert.Equal(["K.Body", "K.Item", "K.Summary", "Lib.Remote"], hosted);
        Assert.Equal(["K.Body", "K.Item", "K.Summary"], unhosted);
    }

    [Theory(DisplayName = "the root attributes of the build are the names it lists, split on semicolons and commas, "
                          + "trimmed, none empty")]
    [InlineData(null, "")]
    [InlineData("A.B", "A.B")]
    [InlineData(" A.B ; C.D,,E ;", "A.B|C.D|E")]
    [InlineData(" ; , ", "")]
    public void Root_attributes_are_listed(string? value, string expected)
    {
        var values = new Dictionary<string, string>();
        if (value is not null) values["build_property.JsonLiteRootAttributes"] = value;

        var names = JsonCodecGenerator.RootAttributesOf(new BuildProperties(values).GlobalOptions);

        Assert.Equal(expected, string.Join("|", names));
    }

    [Fact(DisplayName = "a source that never names JsonLiteResult yields no result root")]
    public void A_source_without_the_name_has_no_result_root() =>
        Assert.Empty(JsonCodecGenerator.ResultRoots(Compile("namespace N { public class C { } }"), default));

    private static GeneratorCompileHarness.Outcome Run(string source, string? mode, bool preCompile = false)
    {
        var values = new Dictionary<string, string>();
        if (mode is not null) values["build_property.ApiLiteJson"] = mode;
        if (preCompile) values["build_property.ApiLitePreCompile"] = "true";
        return GeneratorCompileHarness.Run(Compile(source), new BuildProperties(values), new JsonCodecGenerator());
    }

    private const string Body = """
        using Neemle.ApiLite;
        namespace B { [McpEnvelope] public sealed record Payload(string Name); }
        """;

    [Theory(DisplayName = "a JSON mode that names no path is APILITE029 and the jsonlite path is used; the two named "
                          + "modes are not reported, and the temporary stj path writes no codec")]
    [InlineData(null, false, true)]
    [InlineData("jsonlite", false, true)]
    [InlineData("stj", false, false)]
    [InlineData("bogus", false, true)]
    [InlineData("jsonlite", true, false)]
    public void The_json_mode_is_checked(string? mode, bool preCompile, bool writesCodec)
    {
        var run = Run(Body, mode, preCompile);

        Assert.Equal(mode == "bogus" && !preCompile ? 1 : 0, run.Diagnostics.Count(d => d.Id == "APILITE029"));
        Assert.Equal(writesCodec, run.Result.Results.Single().GeneratedSources.Length > 0);
    }

    [Fact(DisplayName = "a build setting json.lite does not know is reported, whether or not the source has a root")]
    public void A_setting_problem_is_reported()
    {
        var values = new Dictionary<string, string> { ["build_property.JsonLiteNaming"] = "Sideways" };
        var run = GeneratorCompileHarness.Run(
            Compile("namespace N { public class C { } }"), new BuildProperties(values), new JsonCodecGenerator());

        Assert.Contains(run.Diagnostics, d => d.Id.StartsWith("JSONLITE", StringComparison.Ordinal));
        Assert.Empty(run.Result.Results.Single().GeneratedSources);
    }

    [Fact(DisplayName = "a member json.lite cannot write is reported by the plan")]
    public void A_plan_problem_is_reported()
    {
        const string source = """
            using System;
            using Neemle.ApiLite;
            namespace B { [McpEnvelope] public sealed record Payload(string Name, Action Callback); }
            """;

        var run = Run(source, null);

        Assert.Contains(run.Diagnostics, d => d.Id == "JSONLITE001");
    }

    [Fact(DisplayName = "a source with nothing to write a codec for writes none")]
    public void An_empty_plan_writes_no_source() =>
        Assert.Empty(Run("namespace N { public class C { } }", null).Result.Results.Single().GeneratedSources);
}
