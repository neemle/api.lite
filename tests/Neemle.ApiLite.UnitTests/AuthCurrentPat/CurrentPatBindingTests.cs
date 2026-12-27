using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

// The host's own token types a fixture tool asks for. They live here so that a test can write their mappers.
public sealed record SamplePat(string Owner);

public interface ISampleToken
{
    string Owner { get; }
}

public sealed record SampleToken(string Owner) : ISampleToken;

public static class SampleEnvelope<T>
{
    public sealed class Token;
}

// APIL-138: a [CurrentPat] parameter of a host type on an MCP tool, filled by the application's IPatMapper<TPat>.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class CurrentPatBindingTests
{
    private const string User = "11111111-1111-1111-1111-111111111111";

    private const string Tools = """
        public class PatTools
        {
            private static Task<Outcome<Thing>> Named(string name)
            {
                McpSecurityFixtures.Ran++;
                return Task.FromResult(Outcome<Thing>.Ok(new Thing(Guid.Empty, name)));
            }

            [Authorize]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("pat.optional", Description = "d", Mask = "m", View = typeof(ThingView),
                Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Optional([CurrentPat] SamplePat? pat) => Named(pat?.Owner ?? "nobody");

            [Authorize]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("pat.required", Description = "d", Mask = "m", View = typeof(ThingView),
                Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Required([CurrentPat] ISampleToken token) => Named(token.Owner);

            [Authorize]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("pat.caller", Description = "d", Mask = "m", View = typeof(ThingView),
                Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Caller([CurrentPat] McpCaller caller) => Named(caller.UserId!);

            [Authorize]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("pat.throwing", Description = "d", Mask = "m", View = typeof(ThingView),
                Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Throwing() => throw new InvalidOperationException("boom");
        }
        """;

    private static readonly Lazy<McpSecurityHarness.Built> Built = new(() =>
        McpSecurityHarness.Compile(McpSecurityHarness.DeclaredVariant(Tools), loaded: true));

    private sealed class Mapper<T>(Func<AuthPrincipal, T?> map) : IPatMapper<T>
        where T : class
    {
        internal int Calls { get; private set; }

        public PatMapping<T>? From(AuthPrincipal principal)
        {
            Calls++;
            return map(principal) is { } token ? new PatMapping<T>(principal.Subject, token) : null;
        }
    }

    private static Mapper<SamplePat> Pats() => new(_ => new SamplePat("owner-1"));

    private static Mapper<ISampleToken> Tokens() => new(_ => new SampleToken("owner-2"));

    private static AuthPrincipal Principal(CredentialKind kind = CredentialKind.Pat) => new(User, "pat", kind);

    private static McpSecurityHarness.Answer Call(
        string tool, AuthPrincipal? principal, IPatMapper<SamplePat>? pats = null,
        IPatMapper<ISampleToken>? tokens = null)
    {
        McpSecurityFixtures.Reset();
        var services = new ServiceCollection().AddSingleton<IAdmissionStage, McpSecurityFixtures.Stage>()
            .AddSingleton<McpSecurityFixtures.DeclaredAudit>();
        if (pats is not null) services.AddSingleton(pats);
        if (tokens is not null) services.AddSingleton(tokens);
        var provider = services.BuildServiceProvider();

        using var request = JsonDocument.Parse(McpCallBody.Of(tool));
        var wire = Built.Value.Registration.Create(provider)
            .AnswerAsync(
                "tools/call", request.RootElement.Clone(), "2", new McpCaller(User, principal), provider,
                new ApiLiteOptions())
            .GetAwaiter().GetResult();
        return McpSecurityHarness.Read(wire);
    }

    [Fact(DisplayName = "[UC-031] [APIL-138 AC1] a PAT caller's parameters hold what the application's mapper answers")]
    public void The_mapper_fills_the_parameter()
    {
        var optional = Call("pat.optional", Principal(), pats: Pats());
        var required = Call("pat.required", Principal(), tokens: Tokens());

        Assert.False(optional.IsError, optional.Wire);
        Assert.Contains("owner-1", optional.Text);
        Assert.False(required.IsError, required.Wire);
        Assert.Contains("owner-2", required.Text);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-138 AC2] without a PAT principal the mapper is not asked: a nullable "
        + "parameter is null and a non-nullable one answers Unauthorized without running")]
    [InlineData(null)]
    [InlineData(CredentialKind.Bearer)]
    public void Another_caller_has_no_token(CredentialKind? kind)
    {
        var principal = kind is { } given ? Principal(given) : null;
        var (pats, tokens) = (Pats(), Tokens());

        var optional = Call("pat.optional", principal, pats: pats);
        Assert.Contains("nobody", optional.Text);

        var required = Call("pat.required", principal, tokens: tokens);
        Assert.Equal((true, "Unauthorized"), (required.IsError, required.Text));
        Assert.Equal(0, McpSecurityFixtures.Ran);
        Assert.Equal((0, 0), (pats.Calls, tokens.Calls));
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-138 AC2] a null mapping, or no mapper, is no token")]
    public void No_mapping_is_no_token()
    {
        var unmapped = Call("pat.optional", Principal(), pats: new Mapper<SamplePat>(_ => null));
        var unregistered = Call("pat.optional", Principal());

        Assert.Contains("nobody", unmapped.Text);
        Assert.Contains("nobody", unregistered.Text);

        var required = Call("pat.required", Principal(), tokens: new Mapper<ISampleToken>(_ => null));
        Assert.Equal((true, "Unauthorized"), (required.IsError, required.Text));
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    private static string Answered(Func<McpSecurityHarness.Answer> call)
    {
        try
        {
            return call().Wire;
        }
        catch (InvalidOperationException e)
        {
            return "thrown " + e.GetType().Name;
        }
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-138 AC6] a mapper that throws answers what an action that throws answers, "
        + "and the action does not run")]
    public void A_throwing_mapper_is_not_translated()
    {
        var throwing = new Mapper<SamplePat>(_ => throw new InvalidOperationException("boom"));

        var mapper = Answered(() => Call("pat.optional", Principal(), pats: throwing));
        Assert.Equal(0, McpSecurityFixtures.Ran);

        Assert.Equal(Answered(() => Call("pat.throwing", Principal())), mapper);
    }

    [Fact(DisplayName = "[UC-031] [APIL-138 AC4] a McpCaller parameter is handed the caller, with no mapper read")]
    public void The_caller_form_is_unchanged()
    {
        var answer = Call("pat.caller", Principal(CredentialKind.Bearer));

        Assert.Contains(User, answer.Text);
        var wrapper = Built.Value.Tools;
        Assert.DoesNotContain("PatBinding.From<global::Neemle.ApiLite.McpCaller>", wrapper);
    }

    [Theory(DisplayName = "[SEC][UC-031] [APIL-138 AC4] a string, an object, a value type and an array stay refused")]
    [InlineData("string")]
    [InlineData("object")]
    [InlineData("Guid")]
    [InlineData("int[]")]
    public void Other_types_are_refused(string type)
    {
        var source = McpSecurityHarness.DeclaredVariant($$"""
            public class Refused
            {
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("pat.refused", Description = "d", Mask = "m", View = typeof(ThingView),
                    Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Run([CurrentPat] {{type}} token) => Act.Run();
            }
            """);

        var built = McpSecurityHarness.Compile(source);

        Assert.Contains(
            built.Diagnostics,
            d => d.Id == "APILITE007" && d.GetMessage().Contains(
                "the wrapper holds the authenticated caller as Neemle.ApiLite.McpCaller", StringComparison.Ordinal));
        Assert.DoesNotContain("IPatMapper", built.RegistrationText);
    }

    private static void Start(Action<IServiceCollection>? services = null) => ChainHost.Start(
        o => o.Auth.Mcp.Use(new FakeAuthenticationProvider("pat", FakeAuthStep.Anonymous())),
        rest: false, mcpHost: Built.Value.Registration,
        configureServices: collection =>
        {
            collection.AddSingleton<McpSecurityFixtures.DeclaredAudit>();
            services?.Invoke(collection);
        });

    [Fact(DisplayName = "[SEC][UC-031] [APIL-138 AC3] MapApiLite refuses a non-nullable token parameter with no "
        + "mapper, naming the service and the tool; a nullable one asks for none")]
    public void A_missing_mapper_is_a_start_up_refusal()
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Start());

        Assert.Contains("IPatMapper", refused.Message);
        Assert.Contains("PatTools.Required (MCP tool pat.required)", refused.Message);
        Assert.DoesNotContain("SamplePat", refused.Message);
        Start(s => s.AddSingleton<IPatMapper<ISampleToken>>(Tokens()));
    }

    [Fact(DisplayName = "[UC-031] [APIL-138 AC3] a missing mapper is written as the C# type to register, a token nested "
        + "in a generic class included")]
    public void A_missing_mapper_is_written_in_csharp()
    {
        var registered = new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceProviderIsService>();
        var module = new ApiLiteModule(
            "spelled", _ => { }, "", "",
            [
                new ApiLiteRequirement(typeof(IPatMapper<SampleEnvelope<int>.Token>), "Tools.Run"),
                new ApiLiteRequirement(typeof(IPatMapper<SampleEnvelope<int>.Token[]>), "Tools.Zip"),
            ]);

        var refused = ApiLiteExtensions.Missing(registered, [module]).ToList();
        var missing = Assert.Single(refused, line => line.Contains("needed by spelled: Tools.Run"));

        Assert.Contains(refused, line => line.Contains("IPatMapper<Neemle.ApiLite.Tests.SampleEnvelope<System.Int32>.Token[]>"));

        Assert.Contains(
            "AddSingleton<Neemle.ApiLite.IPatMapper<Neemle.ApiLite.Tests.SampleEnvelope<System.Int32>.Token>, "
            + "YourImplementation>()", missing);
    }
}
