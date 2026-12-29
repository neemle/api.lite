using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using Role = Neemle.ApiLite.Generator.ArgumentRole;

namespace Neemle.ApiLite.Tests;

// APIL-221: an ArgumentPlan read from actions no [McpTool] marks, as a protocol generator would read one: the marks of
// each argument, and the names more than one sent argument takes.
[Trait("Layer", "Unit")]
public sealed class ArgumentPlanUnmarkedTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading;
        using Neemle.ApiLite;

        namespace Unmarked
        {
            public sealed record Patch(Guid Id, string? Title, Clearable<int> Rank, IReadOnlyList<Guid>? Links);
            public sealed record Holder(Uri Address);
            public sealed record Signed(string User);

            public sealed class Actions
            {
                public void Marks(
                    Guid id, Guid? maybe, bool? flag, DateTime? since, Neemle.JsonLite.JsonLiteValue raw,
                    Clearable<Guid> owner, StrictNumeric<double> share, List<string> tags) { }

                public void Clash(Guid id, Patch patch) { }

                public void Supplied(
                    [CurrentUser] Guid user, Signed body, [CurrentPat] McpCaller pat, CancellationToken abort) { }

                public void Refused(string address, Holder holder) { }
        #nullable disable
                public void Oblivious(Guid? maybe, int? count, string text) { }
        #nullable restore
            }
        }
        """;

    private const string Library = """
        namespace Lib
        {
            public sealed class Actions
            {
                public void Read(System.Guid? id, int? count) { }
            }
        }
        """;

    private static readonly CSharpCompilation Compiled = Compile();

    private static CSharpCompilation Compile()
    {
        var compilation = GeneratorCompileHarness.Compile("Unmarked", Source, McpGoldenReferences.All());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return compilation;
    }

    private static ArgumentPlan Read(string action)
    {
        var method = Compiled.GetTypeByMetadataName("Unmarked.Actions")!
            .GetMembers(action).OfType<IMethodSymbol>().Single();
        return new McpToolGenerator().PlanOf(method, Compiled);
    }

    [Fact(DisplayName = "[APIL-221] AC5 with no [McpTool] the plan says what must be sent, what may be null and what "
        + "has three states")]
    public void The_marks_are_in_the_plan()
    {
        (string, Role, bool, bool)[] expected =
            [
                ("id", Role.Scalar, true, false), ("maybe", Role.Scalar, false, true),
                ("flag", Role.Scalar, false, true), ("since", Role.Scalar, false, true),
                ("raw", Role.Scalar, true, false), ("owner", Role.ThreeState, false, false),
                ("share", Role.ThreeState, false, false), ("tags", Role.Set, false, false),
            ];

        Assert.Equal(expected, Read("Marks").Entries.Select(x => (x.Name, x.Role, x.Required, x.Nullable)));
    }

    [Fact(DisplayName = "[APIL-221] a nullable value type of code with annotations off may be null")]
    public void An_oblivious_nullable_value_may_be_null()
    {
        (bool, bool)[] expected = [(false, true), (false, true), (true, false)];

        Assert.Equal(expected, Read("Oblivious").Entries.Select(x => (x.Required, x.Nullable)));
    }

    [Fact(DisplayName = "[APIL-221] a nullable value of a referenced assembly built with annotations off may be null")]
    public void A_referenced_nullable_value_may_be_null()
    {
        var library = GeneratorCompileHarness.Compile("Lib", Library, McpGoldenReferences.All(), nullable: false);
        var compilation = GeneratorCompileHarness.Compile(
            "UsesLib", "", [.. McpGoldenReferences.All(), GeneratorCompileHarness.ImageReference(library)]);
        var method = compilation.GetTypeByMetadataName("Lib.Actions")!
            .GetMembers("Read").OfType<IMethodSymbol>().Single();

        var entries = new McpToolGenerator().PlanOf(method, compilation).Entries;

        Assert.Equal([(false, true), (false, true)], entries.Select(x => (x.Required, x.Nullable)).ToArray());
    }

    [Fact(DisplayName = "[APIL-221] AC2 a default name two sent arguments take is told by the plan, with their slots")]
    public void A_name_taken_twice_is_found()
    {
        var twice = Assert.Single(Read("Clash").Twice(x => [x.Name]));

        Assert.Equal("id", twice.Key);
        Assert.Equal(["id", "patch.Id"], twice.ToArray());
    }

    [Theory(DisplayName = "[APIL-221] an argument the framework supplies, or the plan refuses, takes no name")]
    [InlineData("Supplied")]
    [InlineData("Refused")]
    public void An_unsent_argument_takes_no_name(string action) => Assert.Empty(Read(action).Twice(x => [x.Name]));

    [Fact(DisplayName = "[APIL-221] AC2 the names are those the reader of the plan gives, in ordinal order, a slot "
        + "once for each time")]
    public void The_reader_names_the_arguments()
    {
        var twice = Read("Clash").Twice(x => x.Member == "Title" ? ["b", "b", "a", "a"] : [x.Slot]);

        Assert.Equal(["a", "b"], twice.Select(x => x.Key).ToArray());
        Assert.Equal(["patch.Title", "patch.Title"], twice[0].ToArray());
    }
}
