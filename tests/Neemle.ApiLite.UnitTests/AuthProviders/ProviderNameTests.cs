using Xunit;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProviderNameTests
{
    public static TheoryData<string> Refused => new() { "", " ", "a b", "a/b", "a:b", "café", "@bearer", " a", "a ", "a\nb", "a@b" };

    public static TheoryData<string> Accepted => new() { "a_b", "a.b", "a-b", "123", "MiXeD", "_", ".", "-", "a" };

    private static IReadOnlyList<string> Refusals(ApiLiteOptions options) => AuthStartup.Refusals(options.Auth, [], []);

    [Theory(DisplayName = "[SEC][UC-029] a provider name outside ^[a-zA-Z0-9._-]+$ is refused at start-up naming the surface and the name")]
    [MemberData(nameof(Refused))]
    public void A_name_outside_the_key_rule_is_refused(string name)
    {
        var options = new ApiLiteOptions();
        options.Auth.Rest.Use(new StubProvider(name));

        var line = Assert.Single(Refusals(options));

        Assert.StartsWith("Auth.Rest has a provider named '" + name + "', which is not an OpenAPI component name", line, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-029] a provider name inside ^[a-zA-Z0-9._-]+$ is accepted")]
    [MemberData(nameof(Accepted))]
    public void A_name_inside_the_key_rule_is_accepted(string name)
    {
        var options = new ApiLiteOptions();
        options.Auth.Mcp.Use(new StubProvider(name));

        Assert.Empty(Refusals(options));
    }

    [Fact(DisplayName = "[SEC][UC-029] a null provider name is refused like any other name outside the rule")]
    public void A_null_name_is_refused()
    {
        var options = new ApiLiteOptions();
        options.Auth.Rest.Use(new StubProvider(null));

        Assert.Single(Refusals(options));
    }

    [Fact(DisplayName = "[SEC][UC-029] names that differ only by case are distinct names")]
    public void Case_differing_names_are_distinct()
    {
        var options = new ApiLiteOptions();
        options.Auth.Rest.Use(new StubProvider("Bearer")).Use(new StubProvider("bearer")).Use(new StubProvider("BEARER"));

        Assert.Empty(Refusals(options));
    }

    [Fact(DisplayName = "[SEC][UC-029] a duplicate name on one surface is refused naming the surface and the name, once")]
    public void A_duplicate_name_is_refused()
    {
        var options = new ApiLiteOptions();
        options.Auth.Rest.Use(new StubProvider("a")).Use(new StubProvider("b")).Use(new StubProvider("a")).Use(new StubProvider("a"));

        var line = Assert.Single(Refusals(options));

        Assert.Equal("Auth.Rest has more than one provider named 'a'.", line);
    }

    [Fact(DisplayName = "[SEC][UC-029] a duplicate name on MCP names the MCP surface")]
    public void A_duplicate_on_mcp_names_mcp()
    {
        var options = new ApiLiteOptions();
        options.Auth.Mcp.Use(new StubProvider("x")).Use(new StubProvider("x"));

        Assert.Equal(["Auth.Mcp has more than one provider named 'x'."], Refusals(options));
    }

    [Fact(DisplayName = "[SEC][UC-029] the same name on two different surfaces is allowed")]
    public void The_same_name_on_two_surfaces_is_allowed()
    {
        var options = new ApiLiteOptions();
        options.Auth.Rest.Use(new StubProvider("same"));
        options.Auth.Mcp.Use(new StubProvider("same"));

        Assert.Empty(Refusals(options));
    }

    [Fact(DisplayName = "[SEC][UC-029] Auth.Use of one provider twice is a duplicate on each surface")]
    public void Using_one_provider_twice_is_a_duplicate_on_each_surface()
    {
        var options = new ApiLiteOptions();
        var provider = new StubProvider("p");
        options.Auth.Use(provider).Use(provider);

        Assert.Equal(
            ["Auth.Rest has more than one provider named 'p'.", "Auth.Mcp has more than one provider named 'p'."],
            Refusals(options));
    }

    [Theory(DisplayName = "[SEC][UC-029] the name rule agrees with the rule of a scheme descriptor name")]
    [MemberData(nameof(Refused))]
    [MemberData(nameof(Accepted))]
    public void The_rule_agrees_with_the_descriptor_rule(string name)
    {
        var accepted = true;
        try { _ = new AuthSchemeDescriptor(name, OpenApiSecuritySchemeObject.Http("bearer")); }
        catch (ArgumentException) { accepted = false; }

        Assert.Equal(accepted, ProviderName.IsValid(name));
    }

    [Fact(DisplayName = "[SEC][UC-029] MapApiLite refuses a duplicate name and a bad name before it maps anything")]
    public void MapApiLite_refuses_names()
    {
        Isolated(() =>
        {
            ApiLiteRegistry.Register(Module("asm"));
            var routes = Build(o => o.Auth.Rest.Use(new StubProvider("a")).Use(new StubProvider("a")).Use(new StubProvider("b c")));

            var thrown = Assert.Throws<InvalidOperationException>(() => routes.MapApiLite());

            Assert.Contains("Auth.Rest has more than one provider named 'a'.", thrown.Message, StringComparison.Ordinal);
            Assert.Contains("Auth.Rest has a provider named 'b c'", thrown.Message, StringComparison.Ordinal);
            Assert.Empty(routes.DataSources);
        });
    }
}
