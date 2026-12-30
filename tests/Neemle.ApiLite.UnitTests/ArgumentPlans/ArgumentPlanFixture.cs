using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-220: actions of every argument shape, read into an ArgumentPlan without a tool declaration of any kind.
internal static class ArgumentPlanFixture
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Planned
        {
            public sealed record Line(string Label);

            public sealed record Draft(
                [property: Required, MaxLength(10)] string Title,
                [property: System.Text.Json.Serialization.JsonRequired] string? Reason,
                IReadOnlyList<Guid> Ids,
                Clearable<int> Rank,
                [property: McpConfiguredMap] ConfiguredFieldMap? Fields,
                [property: ApiParam("free words")] string? Note,
                [property: Neemle.JsonLite.JsonLiteRequired] IReadOnlyList<string>? Tags,
                IReadOnlyList<Line> Lines);

            public sealed record Broken(string Title, Uri Address, string Tail);

            public sealed class Actions
            {
                public void Framework(
                    [CurrentUser] Guid user, string name, [CurrentPat] McpCaller pat, CancellationToken abort) { }

                public void Scalars(
                    Guid id, Guid? maybe, int count, string? text, Clearable<Guid> owner, StrictNumeric<int> quota,
                    IReadOnlyList<string> tags, List<Guid>? ids, IReadOnlyList<Line> lines) { }

                public void Body([ApiParam("which")] string key, Draft draft) { }

                public void Refused(string before, Uri address, string after) { }

                public void Member(string before, Broken broken, string after) { }

                public void Tokens(CancellationToken first, CancellationToken second, string after) { }

                [McpTool("plain.tool", Description = "d", Mask = "m", EntryMask = "e",
                    PublishedRefusals = new[] { "p" }, Arguments = new[] { "title = heading | name" },
                    AliasHints = new[] { "heading = older" }, Required = new[] { "note" },
                    RequiredGroups = new[] { "heading | name" }, Malformed = new[] { "id = not an id" })]
                public void Declared(Guid id, [ApiParam("the name")] string title, string? note, Draft draft) { }

                public void Bare(Guid id, [ApiParam("the name")] string title, string? note, Draft draft) { }
            }
        }
        """;

    internal static CSharpCompilation Compile()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ArgumentPlanFixture", Source, McpGoldenReferences.All());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return compilation;
    }

    internal static ArgumentPlan Read(
        CSharpCompilation compilation, string action, McpToolGenerator? generator = null)
    {
        var method = compilation.GetTypeByMetadataName("Planned.Actions")!
            .GetMembers(action).OfType<IMethodSymbol>().Single();
        return (generator ?? new McpToolGenerator()).PlanOf(method, compilation);
    }
}
