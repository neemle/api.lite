using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class SkipResourceGatesTests
{
    private const string Source = """
        using System;
        namespace Neemle.ApiLite
        {
            public sealed class ApiControllerAttribute(string prefix = "") : Attribute
            {
                public bool SkipTenantResolution { get; set; }
                public bool SkipResourceGates { get; set; }
                public bool SkipSomethingElse { get; set; }
            }
        }
        [Neemle.ApiLite.ApiController(SkipResourceGates = true)] public sealed class Neutral { public void A() { } }
        [Neemle.ApiLite.ApiController(SkipTenantResolution = true)] public sealed class Old { public void A() { } }
        [Neemle.ApiLite.ApiController(SkipResourceGates = false, SkipSomethingElse = true)]
        public sealed class Unrelated { public void A() { } }
        [Neemle.ApiLite.ApiController] public sealed class Bare { public void A() { } }
        public sealed class Unmarked { public void A() { } }
        """;

    private static readonly CSharpCompilation Host = GeneratorCompileHarness.Compile(
        "Skipping" + Guid.NewGuid().ToString("N"), Source, GeneratorCompileHarness.FrameworkReferences(),
        uniqueName: false);

    private static bool Skips(string type) =>
        ActionSecurity.Of(
            Host.GetTypeByMetadataName(type)!.GetMembers("A").OfType<IMethodSymbol>().Single(),
            ModelDeclarations.Empty).SkipResourceGates;

    [Fact(DisplayName = "a controller skips resource gates by SkipResourceGates and, until the runtime attribute is "
                        + "renamed, by SkipTenantResolution; no other member and no other controller does")]
    public void The_skip_flag_is_read_under_both_spellings()
    {
        Assert.True(Skips("Neutral"));
        Assert.True(Skips("Old"));
        Assert.False(Skips("Unrelated"));
        Assert.False(Skips("Bare"));
        Assert.False(Skips("Unmarked"));
    }

    [Fact(DisplayName = "a controller that skips resource gates runs no model hook, so the route names no token and "
                        + "the reader reports none")]
    public void A_skipping_controller_runs_no_model_hook()
    {
        var skipping = ActionSecurity.Of(
            Host.GetTypeByMetadataName("Neutral")!.GetMembers("A").OfType<IMethodSymbol>().Single(),
            ModelDeclarations.Empty with { Models = [new ModelDeclaration("orgId", "global::System.Guid", "S", null,
                new ModelMethods(null, null, null, null))] },
            System.Collections.Immutable.ImmutableHashSet.Create("orgId")) with { Authorize = true };

        Assert.Equal(["orgId"], skipping.ModelTokens);
        Assert.Empty(skipping.HookTokens);
        Assert.False(skipping.ModelHookRuns);
        Assert.True((skipping with { SkipResourceGates = false }).ModelHookRuns);
    }
}
