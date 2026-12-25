using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpReadGuardEmissionTests
{
    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.JsonLite;

        namespace Guarded
        {
            public sealed record Line(string Title, JsonLiteValue? Any = null, int? Extra = null, Guid? Owner = null);

            public sealed record Done(string Seen);

            public static class DoneView
            {
                public static string Render(Done done) => done.Seen;
            }

            public sealed class ThingController
            {
                [McpTool("things.put", Description = "put", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Put(
                    int? count, string? name, bool? flag, JsonLiteValue? any, IReadOnlyList<Line>? lines,
                    IReadOnlyList<Guid>? ids) =>
                    Task.FromResult(Outcome<Done>.Ok(new Done("")));
            }

            [McpToolHost]
            public partial class FixtureHost : McpHost;
        }
        """;

    private static readonly Lazy<string> Emitted = new(() =>
    {
        var (diagnostics, generated) = GeneratorCompileHarness.Generate(
            GeneratorCompileHarness.Compile("Guarded", Source, GeneratorCompileHarness.ShippedReferences()),
            "ApiLite.McpTools.g.cs", new McpToolGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", diagnostics);
        return GeneratedText.Compact(generated);
    });

    private static void Emits(string expected) =>
        Assert.Contains(GeneratedText.Compact(expected), Emitted.Value, StringComparison.Ordinal);

    private static void Omits(string unexpected) =>
        Assert.DoesNotContain(GeneratedText.Compact(unexpected), Emitted.Value, StringComparison.Ordinal);

    [Fact(DisplayName = "[APIL-207 AC13] an optional int or any-value argument is checked before it is read, and a "
                        + "string or a bool argument is left to the checks before dispatch")]
    public void Only_a_parsed_argument_is_checked_at_the_top()
    {
        Emits("""TryReadable(__a, "count", "integer", out var """);
        Omits("""TryReadable(__a, "name" """);
        Omits("""TryReadable(__a, "flag" """);
        Emits("""TryReadable(__a, "any", "json", out var """);
    }

    [Fact(DisplayName = "[APIL-207 AC13] every optional member of a list record with a form is checked, and one that "
                        + "is required is not")]
    public void Every_optional_member_with_a_form_is_checked()
    {
        Emits("""TryReadable(__el, "extra", "integer", out __err)""");
        Emits("""TryReadable(__el, "owner", "uuid", out __err)""");
        Emits("""TryReadable(__el, "any", "json", out __err)""");
        Omits("""TryReadable(__el, "title" """);
    }

    [Theory(DisplayName = "[APIL-207 AC13] a list and a Guid set refusal carries the validation kind")]
    [InlineData("__g4")]
    [InlineData("__g5")]
    public void A_set_refusal_is_a_validation_error(string error) =>
        Emits($"""
            return global::Neemle.ApiLite.McpWire.ToolError(__id, {error},
                global::Neemle.ApiLite.McpWire.BuildToolErrorEnvelope(
                    global::Neemle.ApiLite.OutcomeErrorKind.Validation, {error}));
            """);
}
