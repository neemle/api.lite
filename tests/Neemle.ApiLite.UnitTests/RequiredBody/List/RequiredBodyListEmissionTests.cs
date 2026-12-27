using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

// APIL-127 and APIL-129: what the endpoint and the tool emit for required members in list mode. The default mode emits
// none of it.
[Trait("Layer", "Unit")]
public sealed class RequiredBodyListEmissionTests
{
    private const string Source = """
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace ReqShape
        {
            public sealed record Done(string Seen);

            public static class DoneView
            {
                public static string Render(Done done) => done.Seen;
            }

            public sealed record Ruled([property: MinLength(2)] string Name, List<string> Tags);

            public sealed record Bare(string Name, List<string> Tags);

            public sealed record Loose([property: MinLength(2)] string? Note = null);

            public sealed record Free(string? Note = null);

            [ApiController("shape")]
            public sealed class ShapeController
            {
                private static Task<Outcome<Done>> Saw() => Task.FromResult(Outcome<Done>.Ok(new Done("ran")));

                [Post("ruled")]
                [McpTool("s.ruled", Description = "d", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> One(Ruled body) => Saw();

                [Post("bare")]
                [McpTool("s.bare", Description = "d", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Two(Bare body) => Saw();

                [Post("loose")]
                [McpTool("s.loose", Description = "d", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Three(Loose body) => Saw();

                [Post("free")] public Task<Outcome<Done>> Four(Free body) => Saw();
            }

            [McpToolHost]
            public partial class ShapeMcp : McpHost;
        }
        """;

    private static (string Endpoints, string Tools) Emit(string errors)
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "ReqShape", Source, GeneratorCompileHarness.PlatformReferences(), uniqueName: false),
            new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.ApiLiteValidationErrors"] = errors,
            }),
            new ApiGenerator(), new McpToolGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        GeneratorCompileHarness.EmitAndLoad(run);
        return (GeneratorCompileHarness.Flat(run.Text(EndpointRuntimeHarness.EndpointsFile)),
            GeneratorCompileHarness.Flat(run.Text("ApiLite.McpTools.g.cs")));
    }

    private static int Count(string text, string part) => text.Split(part).Length - 1;

    [Fact(DisplayName = "[APIL-127] list mode looks for every member and joins them to the collected errors")]
    public void The_list_endpoint_lists_what_is_missing()
    {
        var code = Emit("list").Endpoints;

        Assert.Equal(2, Count(code, "RequiredBody.FindAllAsync("));
        Assert.Equal(0, Count(code, "RequiredBody.FindAsync("));
        Assert.Equal(1, Count(code, "RequiredBody.AddTo("));
        Assert.Contains("RequiredBody.ListBody(__missing)", code, Ordinal);
    }

    [Fact(DisplayName = "[APIL-129] list mode adds the lists a call leaves out to the errors, with or without rules")]
    public void The_list_tool_lists_what_is_unsent()
    {
        var code = Emit("list").Tools;

        Assert.Equal(2, Count(code, "RequiredBody.AddTo("));
        Assert.Equal(2, Count(code, "McpArgs.Unsent("));
        Assert.Equal(2, Count(code, "GeneratedValidation.Collect("));
    }

    [Fact(DisplayName = "[APIL-127] the default mode emits none of the list-mode calls")]
    public void The_default_mode_is_unchanged()
    {
        var (endpoints, tools) = Emit("first");

        Assert.Equal(2, Count(endpoints, "RequiredBody.FindAsync("));
        Assert.DoesNotContain("FindAllAsync", endpoints, Ordinal);
        Assert.DoesNotContain("ListBody", endpoints, Ordinal);
        Assert.DoesNotContain("RequiredBody.AddTo", endpoints + tools, Ordinal);
        Assert.Equal(2, Count(tools, "McpArgs.Unsent("));
    }
}
