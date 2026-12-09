using Xunit;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AnyOfRequirementTests
{
    private interface INeeded;

    private static ApiLiteAuthOptions Auth(Action<ApiLiteAuthOptions>? configure = null)
    {
        var auth = new ApiLiteAuthOptions();
        configure?.Invoke(auth);
        return auth;
    }

    [Fact(DisplayName = "[UC-034] a registered IAuthenticator satisfies the any-of requirement of a surface with no provider")]
    public void The_authenticator_satisfies()
    {
        var missing = ApiLiteExtensions.Missing(new Registered(typeof(IAuthenticator)), [Module("asm", Protected("Things.Remove"))], [Host("asm", Protected("T.Auth"))], Auth());

        Assert.Empty(missing);
    }

    [Fact(DisplayName = "[UC-034] a provider on the surface satisfies the any-of requirement without an IAuthenticator")]
    public void A_provider_satisfies()
    {
        var auth = Auth(a => { a.Rest.Use(new StubProvider("r")); a.Mcp.Use(new StubProvider("m")); });

        var missing = ApiLiteExtensions.Missing(new Registered(), [Module("asm", Protected("Things.Remove"))], [Host("asm", Protected("T.Auth"))], auth);

        Assert.Empty(missing);
    }

    [Fact(DisplayName = "[UC-034] with neither, the refusal names IAuthenticator and the provider list of the surface")]
    public void Neither_names_both()
    {
        var missing = ApiLiteExtensions.Missing(new Registered(), [Module("asm", Protected("Things.Remove"))], null, Auth());

        var line = Assert.Single(missing);
        Assert.Equal(
            "- Neemle.ApiLite.IAuthenticator, needed by asm: Things.Remove. Register an implementation, for example "
            + "builder.Services.AddSingleton<Neemle.ApiLite.IAuthenticator, YourImplementation>(), "
            + "or add an IAuthenticationProvider with options.Auth.Rest.Use(provider)",
            line);
    }

    [Fact(DisplayName = "[UC-034] a provider on MCP does not satisfy a REST requirement, and a provider on REST does not satisfy an MCP one")]
    public void A_provider_satisfies_its_own_surface_only()
    {
        var onMcp = ApiLiteExtensions.Missing(new Registered(), [Module("asm", Protected("Things.Remove"))], null, Auth(a => a.Mcp.Use(new StubProvider("m"))));
        var onRest = ApiLiteExtensions.Missing(new Registered(), [], [Host("asm", Protected("T.Auth"))], Auth(a => a.Rest.Use(new StubProvider("r"))));

        Assert.Contains("options.Auth.Rest.Use(provider)", Assert.Single(onMcp), StringComparison.Ordinal);
        Assert.Contains("options.Auth.Mcp.Use(provider)", Assert.Single(onRest), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[UC-034] when both surfaces are unmet the refusal offers both lists and names each action once")]
    public void Both_surfaces_unmet()
    {
        var missing = ApiLiteExtensions.Missing(new Registered(), [Module("asm", Protected("Things.Remove"))], [Host("asm", Protected("T.Auth"))], Auth());

        var line = Assert.Single(missing);
        Assert.EndsWith(", or add an IAuthenticationProvider with options.Auth.Rest.Use(provider) or options.Auth.Mcp.Use(provider)", line, StringComparison.Ordinal);
        Assert.Contains("needed by asm: Things.Remove; asm: T.Auth.", line, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[UC-034] the any-of form is declared on the requirement: another service with OrProviderOn is satisfied by a provider")]
    public void The_form_is_declared_on_the_requirement()
    {
        var needs = new ApiLiteRequirement(typeof(INeeded), "Things.Read") { OrProviderOn = AuthSurface.Rest };
        var modules = new[] { Module("asm", needs) };

        var unmet = ApiLiteExtensions.Missing(new Registered(), modules, null, Auth());
        var met = ApiLiteExtensions.Missing(new Registered(), modules, null, Auth(a => a.Rest.Use(new StubProvider("r"))));
        var service = ApiLiteExtensions.Missing(new Registered(typeof(INeeded)), modules, null, Auth());

        Assert.Contains("options.Auth.Rest.Use(provider)", Assert.Single(unmet), StringComparison.Ordinal);
        Assert.Empty(met);
        Assert.Empty(service);
    }

    [Fact(DisplayName = "[UC-034] a requirement of another service without the any-of form is unchanged: no provider satisfies it and no hint is added")]
    public void Other_requirements_are_unchanged()
    {
        var missing = ApiLiteExtensions.Missing(
            new Registered(), [Module("asm", new ApiLiteRequirement(typeof(INeeded), "Things.Read"))], null,
            Auth(a => a.Use(new StubProvider("p"))));

        Assert.Equal(
            ["- " + typeof(INeeded).FullName + ", needed by asm: Things.Read. Register an implementation, for example "
             + "builder.Services.AddSingleton<" + typeof(INeeded).FullName + ", YourImplementation>()"],
            missing);
    }

    [Fact(DisplayName = "[UC-034] called without the options, the requirement rows are exactly the rows of the earlier release")]
    public void Without_options_the_rows_are_unchanged()
    {
        var missing = ApiLiteExtensions.Missing(new Registered(), [Module("asm", Protected("Things.Remove"))]);

        Assert.Equal(
            ["- Neemle.ApiLite.IAuthenticator, needed by asm: Things.Remove. Register an implementation, for example "
             + "builder.Services.AddSingleton<Neemle.ApiLite.IAuthenticator, YourImplementation>()"],
            missing);
    }

    [Fact(DisplayName = "[UC-034] the any-of form defaults to none on a requirement built the way the generator builds it")]
    public void The_default_is_none()
    {
        Assert.Null(new ApiLiteRequirement(typeof(IAuthenticator), "x").OrProviderOn);
    }
}
