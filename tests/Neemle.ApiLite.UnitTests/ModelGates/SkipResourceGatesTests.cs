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

    [Fact(DisplayName = "a controller that skips resource gates runs no model hook for any of its actions, one that "
                        + "does not runs it for the authenticated ones that name a declared token")]
    public void A_skipping_controller_runs_no_model_hook()
    {
        const string members = """
            [Authorize] [Get("a/{orgId}")] public Task A() => Task.CompletedTask;
            [Authorize] [Get("b/{orgId}/{projectId}")] public Task B() => Task.CompletedTask;
            [Get("c/{orgId}")] public Task C() => Task.CompletedTask;
            """;
        ApiGenerator.Controller Read(string attributes)
        {
            var compilation = GateHost.Compile(members, attributes);
            return ApiGenerator.ReadController(
                compilation.GetTypeByMetadataName("C")!, ModelDeclarations.Read(compilation));
        }

        var skipping = Read("(SkipTenantResolution = true)").Actions;
        var running = Read("").Actions;

        Assert.All(skipping, a => Assert.Empty(a.HookTokens));
        Assert.All(skipping, a => Assert.False(a.ModelHookRuns));
        Assert.All(skipping, a => Assert.NotEmpty(a.RouteTokens));
        Assert.Equal(["orgId"], running[0].HookTokens);
        Assert.Equal(["orgId", "projectId"], running[1].HookTokens);
        Assert.True(running[0].ModelHookRuns && running[1].ModelHookRuns);
        Assert.False(running[2].ModelHookRuns);
    }
}
