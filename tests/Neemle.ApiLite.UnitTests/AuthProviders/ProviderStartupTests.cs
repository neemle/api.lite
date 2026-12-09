using Microsoft.AspNetCore.Builder;
using Xunit;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProviderStartupTests
{
    private static IReadOnlyList<string> Refusals(
        ApiLiteOptions options, ApiLiteModule[]? modules = null, ApiLiteMcpHostRegistration[]? hosts = null) =>
        AuthStartup.Refusals(options.Auth, modules ?? [], hosts ?? []);

    [Fact(DisplayName = "[SEC][UC-029] REST set to None() with protected actions refuses with the fixed text, naming the surface and every action")]
    public void Rest_none_with_protected_actions()
    {
        var options = new ApiLiteOptions();
        options.Auth.Rest.None();

        var lines = Refusals(options, [Module("asm", Protected("Things.Remove, Things.List"))]);

        Assert.Equal(["Auth.Rest has no provider but 2 protected actions need a caller: Things.Remove, Things.List."], lines);
    }

    [Fact(DisplayName = "[SEC][UC-029] MCP set to None() with protected tools refuses with the fixed text, saying tools")]
    public void Mcp_none_with_protected_tools()
    {
        var options = new ApiLiteOptions();
        options.Auth.Mcp.None();

        var lines = Refusals(options, hosts: [Host("asm", Protected("T.Auth (MCP tool t.auth), T.Other (MCP tool t.other)"))]);

        Assert.Equal(
            ["Auth.Mcp has no provider but 2 protected tools need a caller: T.Auth (MCP tool t.auth), T.Other (MCP tool t.other)."],
            lines);
    }

    [Fact(DisplayName = "[SEC][UC-029] more actions than the generator names are counted, and the list ends with how many are not named")]
    public void More_actions_than_named_are_counted()
    {
        var options = new ApiLiteOptions();
        options.Auth.Rest.None();

        var lines = Refusals(options, [Module("asm", Protected("A.a, B.b, C.c and 4 more"))]);

        Assert.Equal(["Auth.Rest has no provider but 7 protected actions need a caller: A.a, B.b, C.c and 4 more."], lines);
    }

    [Fact(DisplayName = "[SEC][UC-029] the actions of several assemblies are counted together, ordered by assembly name")]
    public void Several_assemblies_are_counted_together()
    {
        var options = new ApiLiteOptions();
        options.Auth.Rest.None();

        var lines = Refusals(options, [Module("zz", Protected("Z.z")), Module("aa", Protected("A.a, A.b and 2 more"))]);

        Assert.Equal(["Auth.Rest has no provider but 5 protected actions need a caller: A.a, A.b, Z.z and 2 more."], lines);
    }

    [Fact(DisplayName = "[SEC][UC-029] a requirement of any other service is not a protected action")]
    public void Other_services_are_not_protected_actions()
    {
        var options = new ApiLiteOptions();
        options.Auth.Rest.None();

        var lines = Refusals(options, [Module("asm", new ApiLiteRequirement(typeof(IAuthorizer), "Things.Update"))]);

        Assert.Empty(lines);
    }

    [Fact(DisplayName = "[SEC][UC-029] an empty list on a surface with no protected action starts")]
    public void None_without_protected_actions_starts()
    {
        var options = new ApiLiteOptions();
        options.Auth.Rest.None();
        options.Auth.Mcp.None();

        Assert.Empty(Refusals(options, [Module("asm")], [Host("asm")]));
        Isolated(() =>
        {
            ApiLiteRegistry.Register(Module("asm"));
            var routes = Build(o => { o.Auth.Rest.None(); o.Auth.Mcp.None(); });

            routes.MapApiLite();

            Assert.NotEmpty(routes.DataSources);
        });
    }

    [Fact(DisplayName = "[SEC][UC-029] an MCP host registered without requirements has no protected tool, and the earlier three-argument registration is still accepted")]
    public void A_host_without_requirements_has_no_protected_tool()
    {
        var options = new ApiLiteOptions();
        options.Auth.Mcp.None();
        var earlier = new ApiLiteMcpHostRegistration("asm", "Host", _ => throw new NotSupportedException());

        Assert.Null(earlier.Requires);
        Assert.Empty(Refusals(options, hosts: [earlier]));
        Assert.Empty(ApiLiteExtensions.Missing(new Registered(), [], [earlier], options.Auth));
    }

    [Fact(DisplayName = "[SEC][UC-029] a surface that was never configured is not refused by the provider check: the IAuthenticator requirement answers for it")]
    public void Never_configured_is_left_to_the_requirement()
    {
        var options = new ApiLiteOptions();

        Assert.Empty(Refusals(options, [Module("asm", Protected("Things.Remove"))], [Host("asm", Protected("T.Auth"))]));
    }

    [Fact(DisplayName = "[SEC][UC-029] a surface with a provider is not refused for its protected actions")]
    public void A_configured_surface_starts()
    {
        var options = new ApiLiteOptions();
        options.Auth.Rest.Use(new StubProvider("a"));

        Assert.Empty(Refusals(options, [Module("asm", Protected("Things.Remove"))]));
    }

    [Fact(DisplayName = "[SEC][UC-029] each surface is judged alone: MCP with a provider starts while REST set to None() is refused")]
    public void Surfaces_are_judged_alone()
    {
        var options = new ApiLiteOptions();
        options.Auth.Rest.None();
        options.Auth.Mcp.Use(new StubProvider("m"));

        var lines = Refusals(options, [Module("asm", Protected("Things.Remove"))], [Host("asm", Protected("T.Auth"))]);

        Assert.Equal(["Auth.Rest has no provider but 1 protected actions need a caller: Things.Remove."], lines);
    }

    [Fact(DisplayName = "[SEC][UC-029] MapApiLite refuses None() with protected actions with the fixed text even when an IAuthenticator is registered, and maps no route")]
    public void MapApiLite_refuses_none_with_protected_actions()
    {
        Isolated(() =>
        {
            ApiLiteRegistry.Register(Module("asm", Protected("Things.Remove, Things.List")));
            var routes = Build(o => o.Auth.Rest.None(), typeof(IAuthenticator));

            var thrown = Assert.Throws<InvalidOperationException>(() => routes.MapApiLite());

            Assert.Contains(
                "- Auth.Rest has no provider but 2 protected actions need a caller: Things.Remove, Things.List.",
                thrown.Message, StringComparison.Ordinal);
            Assert.Empty(routes.DataSources);
        });
    }

    [Fact(DisplayName = "[SEC][UC-029] MapApiLite refuses None() on the MCP surface with the fixed text")]
    public void MapApiLite_refuses_mcp_none()
    {
        Isolated(() =>
        {
            ApiLiteRegistry.RegisterMcpHost(Host("asm", Protected("T.Auth (MCP tool t.auth)")));
            var routes = Build(o => o.Auth.Mcp.None());

            var thrown = Assert.Throws<InvalidOperationException>(() => routes.MapApiLite());

            Assert.Contains(
                "Auth.Mcp has no provider but 1 protected tools need a caller: T.Auth (MCP tool t.auth).",
                thrown.Message, StringComparison.Ordinal);
        });
    }

    [Fact(DisplayName = "[SEC][UC-029] a host with neither an IAuthenticator nor a provider on a surface with protected actions refuses naming IAuthenticator")]
    public void Neither_refuses_naming_the_service()
    {
        Isolated(() =>
        {
            ApiLiteRegistry.Register(Module("asm", Protected("Things.Remove")));
            var routes = Build(_ => { });

            var thrown = Assert.Throws<InvalidOperationException>(() => routes.MapApiLite());

            Assert.Contains("- Neemle.ApiLite.IAuthenticator, needed by asm: Things.Remove.", thrown.Message, StringComparison.Ordinal);
            Assert.Contains("options.Auth.Rest.Use(provider)", thrown.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("has no provider", thrown.Message, StringComparison.Ordinal);
        });
    }

    [Fact(DisplayName = "[SEC][UC-029] a provider on the surface starts the host without an IAuthenticator")]
    public void A_provider_starts_the_host()
    {
        Isolated(() =>
        {
            ApiLiteRegistry.Register(Module("asm", Protected("Things.Remove")));
            var routes = Build(o => o.Auth.Rest.Use(new StubProvider("a")));

            routes.MapApiLite();

            Assert.NotEmpty(routes.DataSources);
        });
    }
}
