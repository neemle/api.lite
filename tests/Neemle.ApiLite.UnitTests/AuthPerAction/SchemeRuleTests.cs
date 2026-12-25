using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class SchemeRuleTests
{
    private const string Symbols = """
        using Neemle.ApiLite;

        namespace S;

        [Authorize(Scheme = "cls")]
        public class Classed
        {
            public void Inherits() { }
            [Authorize] public void Bare() { }
            [RequirePermission("p")] public void Permitted() { }
            [Authorize(Scheme = null)] public void Unset() { }
            [Authorize(Scheme = "own")] public void Own() { }
        }

        public class Plain
        {
            [Authorize] public void Any() { }
            [Authorize(Scheme = "")] public void Blank() { }
        }
        """;

    [Theory(DisplayName = "[SEC][UC-029] [APIL-137 AC6] a method's Scheme replaces the class's; an attribute without "
        + "one keeps the class's")]
    [InlineData("S.Classed", "Inherits", "cls")]
    [InlineData("S.Classed", "Bare", "cls")]
    [InlineData("S.Classed", "Permitted", "cls")]
    [InlineData("S.Classed", "Unset", "cls")]
    [InlineData("S.Classed", "Own", "own")]
    [InlineData("S.Plain", "Any", null)]
    [InlineData("S.Plain", "Blank", "")]
    public void The_scheme_of_an_action(string type, string method, string? expected)
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            [Path.Combine(AppContext.BaseDirectory, "Neemle.ApiLite.Runtime.dll")]);
        var symbol = GeneratorCompileHarness.Compile("Schemes", Symbols, references)
            .GetTypeByMetadataName(type)!.GetMembers(method).OfType<IMethodSymbol>().Single();

        Assert.Equal(expected, ActionSecurity.Of(symbol).Schemes);
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-137 AC5] the list is split on ',' with nothing trimmed or folded")]
    [InlineData("a,b", "b", true)]
    [InlineData("a,b", "c", false)]
    [InlineData("a, b", "b", false)]
    [InlineData(" a", "a", false)]
    [InlineData("A", "a", false)]
    [InlineData("a", null, false)]
    public void The_list_is_strict(string list, string? scheme, bool permitted) =>
        Assert.Equal(permitted, SchemeList.Permits(list, scheme));

    [Fact(DisplayName = "[SEC][UC-029] [APIL-137 AC8] only a restricted action emits the restriction")]
    public void Only_a_restriction_changes_the_emission()
    {
        var run = PortedDeclaredFixtures.RunAll(
            McpSecurityHarness.DeclaredVariant(SchemeFixture.Controllers), "SchemeText");
        var endpoints = GeneratorCompileHarness.Flat(run.Text("ApiLite.Endpoints.g.cs"));
        var host = GeneratorCompileHarness.Flat(run.Text(RegistrationGenerator.McpHint));
        var unrestricted = McpSecurityHarness.DeclaredFixture.RegistrationText;

        Assert.Equal(2, Regex.Count(endpoints, "WithMetadata"));
        Assert.Contains("Scheme = \"key,jwt\"", endpoints);
        Assert.Contains("Schemes = \"key\"", host);
        Assert.DoesNotContain("Schemes", unrestricted);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-137 AC2] the list and the call ask one scheme predicate")]
    public void The_list_and_the_call_share_one_predicate()
    {
        var runtime = Path.GetDirectoryName(
            LibraryTree.Path("src", "Neemle.ApiLite.Runtime", "Neemle.ApiLite.Runtime.csproj"))!;
        var host = File.ReadAllText(Path.Combine(runtime, "McpHost.cs"));
        var visible = File.ReadAllText(Path.Combine(runtime, "Mcp", "Visibility", "McpVisibleTools.cs"));

        Assert.Equal(1, Regex.Count(host, @"McpVisibleTools\.SchemePermits\("));
        Assert.DoesNotContain("SchemeList", host);
        Assert.Equal(2, Regex.Count(visible, @"\bSchemePermits\("));
        Assert.Equal(1, Regex.Count(visible, @"SchemeList\.Permits\("));
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-137] a restricted row is never a tool every caller sees")]
    public void A_restricted_row_is_not_shared()
    {
        var open = new McpGeneratedToolAccess(false, null, false);

        Assert.True(McpCacheScope.ForEveryCaller(open));
        Assert.False(McpCacheScope.ForEveryCaller(open with { Schemes = "a" }));
    }

    private static HttpContext Request(IServiceProvider services, string? scheme)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        var metadata = scheme is null
            ? EndpointMetadataCollection.Empty
            : new EndpointMetadataCollection(new AuthorizeAttribute { Scheme = scheme });
        context.SetEndpoint(new Endpoint(null, metadata, "restricted"));
        return context;
    }

    private static IServiceProvider Services(IAuthenticator authenticator) => new ServiceCollection()
        .AddSingleton(TimeProvider.System)
        .AddSingleton(authenticator)
        .BuildServiceProvider();

    private static AuthChainStep Step(bool alongsideHost, params IAuthenticationProvider[] providers) =>
        new(AuthSurface.Rest, providers, TimeSpan.FromHours(1), alongsideHost);

    [Fact(DisplayName = "[SEC][UC-029] [APIL-137 AC1] an outcome stashed before the restricted endpoint is refused "
        + "when its principal names a provider outside the list")]
    public async Task A_stashed_principal_is_judged()
    {
        var key = new HeaderProvider("key", advertised: true);
        var context = Request(Services(new ProviderChainAuthenticator()), "key");
        ChainStash.Write(context, ChainOutcome.Authenticated(
            new AuthPrincipal(SchemeFixture.Subject, "jwt", CredentialKind.Bearer)));

        await Step(false, new HeaderProvider("jwt"), key).RunAsync(context);

        Assert.Equal(ChainVerdict.Failed, ChainStash.Read(context)!.Verdict);
        Assert.Equal("Bearer scope=\"key.read\"", ChainStash.Read(context)!.Challenge!.Render());
        Assert.Equal(0, key.Calls);
    }

    [Fact(DisplayName = "[UC-029] [APIL-137] an endpoint that restricts nothing walks every provider")]
    public async Task An_endpoint_without_a_restriction_walks_all()
    {
        var (jwt, key) = (new HeaderProvider("jwt"), new HeaderProvider("key"));

        await Step(false, jwt, key).RunAsync(Request(Services(new ProviderChainAuthenticator()), null));

        Assert.Equal((1, 1), (jwt.Calls, key.Calls));
    }

    private sealed class Own : IAuthenticator
    {
        public string? Authenticate(HttpContext ctx) => SchemeFixture.Subject;
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-137 AC4] a host with no Auth configuration keeps its own authenticator "
        + "behind a restriction to \"bearer\"")]
    public async Task A_legacy_host_keeps_its_authenticator()
    {
        var context = Request(Services(new Own()), "bearer");

        await Step(false).RunAsync(context);

        Assert.Null(ChainStash.Read(context));
        Assert.Equal(
            SchemeFixture.Subject,
            context.RequestServices.GetRequiredService<IAuthenticator>().Authenticate(context));
    }
}
