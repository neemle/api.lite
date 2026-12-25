using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;
using static Neemle.ApiLite.Tests.DelegationLiveHost;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class DelegationLiveHostTests
{
    private const string Mine = "delegation.mine";
    private const string Read = "delegation.read";

    [Fact(DisplayName = "[UC-031] over HTTP a protected REST action and an MCP tool authenticate with the sub as the "
        + "subject, the scopes of the scope claim, the audiences and only the allowlisted claims")]
    public async Task Both_surfaces_authenticate()
    {
        var options = new AspNetDelegationOptions { Claims = ["role"], SubjectClaim = null };
        await using var live = await StartAsync(o => o.Auth.Use(Provider(Jwt, "jwtBearer", options)));

        var authorized = await live.Get(Root + "authorized", "good");
        var permitted = await live.Get(Root + "permitted", "good");
        var mine = await live.Tool(Mine, "good");
        var read = await live.Tool(Read, "good");

        Assert.Equal((200, "ran:authorized"), (authorized.Status, authorized.Body));
        Assert.Equal((200, "ran:permitted"), (permitted.Status, permitted.Body));
        Assert.Contains("row:mine", mine.Body);
        Assert.Contains("row:read", read.Body);
        Assert.Equal(4, Ran);
        Assert.Equal([User + "|things.read", User + "|things.read"], live.Asked.Select(a => a.Asked));
        foreach (var (_, principal) in live.Asked)
        {
            Assert.Equal((User, "jwtBearer", CredentialKind.Bearer),
                (principal.Subject, principal.Scheme, principal.CredentialKind));
            Assert.Equal(["read", "write"], principal.Scopes);
            Assert.Equal(["api://a", "api://b"], principal.Audiences);
            Assert.Equal(["aud", "role"], principal.Claims.Keys.Order(StringComparer.Ordinal));
        }
    }

    [Theory(DisplayName = "[UC-031] over HTTP NameIdentifier comes before sub, and the scp forms and the mapped scp "
        + "name give the same scopes")]
    [InlineData("named", User)]
    [InlineData("other", Other)]
    public async Task The_claim_forms_are_mapped(string token, string subject)
    {
        await using var live = await StartAsync(o => o.Auth.Use(Provider(Jwt, "jwtBearer")));

        var permitted = await live.Get(Root + "permitted", token);

        Assert.Equal(200, permitted.Status);
        var (_, principal) = Assert.Single(live.Asked);
        Assert.Equal(subject, principal.Subject);
        Assert.Equal(["read", "write"], principal.Scopes);
    }

    [Theory(DisplayName = "[SEC][UC-031] a rejected credential, a throwing handler, an unauthenticated principal, no "
        + "usable subject or an unreadable claim is 401 on both surfaces with no challenge, and nothing runs")]
    [InlineData("rejected")]
    [InlineData("boom")]
    [InlineData("unauthenticated")]
    [InlineData("nosubject")]
    [InlineData("blank")]
    [InlineData("badscp")]
    [InlineData("badaud")]
    [InlineData("surrogate")]
    public async Task A_bad_credential_is_refused(string token)
    {
        await using var live = await StartAsync(
            o => o.Auth.Use(Provider(Jwt, "jwtBearer")).Use(Provider(Oidc, "oidc")));

        var rest = await live.Get(Root + "authorized", token);
        var tool = await live.Tool(Mine, token);

        Assert.Equal((401, "{\"error\":\"Unauthorized\"}", ""), rest);
        Assert.Equal((401, ""), (tool.Status, tool.Challenge));
        Assert.Equal((0, 0, 0), (Ran, live.Scripts.Calls(Oidc), live.Scripts.Challenges));
    }

    [Fact(DisplayName = "[SEC][UC-031] no result asks the next provider, and with none left the protected action is "
        + "401 and the protected tool is refused")]
    public async Task No_result_is_anonymous()
    {
        await using var live = await StartAsync(
            o => o.Auth.Use(Provider(Jwt, "jwtBearer")).Use(Provider(Oidc, "oidc")));

        var rest = await live.Get(Root + "authorized", "");
        var tool = await live.Tool(Mine, "");

        Assert.Equal(401, rest.Status);
        Assert.Equal(200, tool.Status);
        Assert.Contains("\"isError\":true", tool.Body);
        Assert.Contains("Unauthorized", tool.Body);
        Assert.Equal((0, 2, 2), (Ran, live.Scripts.Calls(Jwt), live.Scripts.Calls(Oidc)));
    }

    [Fact(DisplayName = "[UC-031] jwt on REST and oidc on MCP ask their own scheme only")]
    public async Task Two_schemes_are_independent()
    {
        await using var live = await StartAsync(o =>
        {
            o.Auth.Rest.Use(Provider(Jwt, "jwtBearer"));
            o.Auth.Mcp.Use(Provider(Oidc, "oidc"));
        });

        var rest = await live.Get(Root + "permitted", "good");
        var tool = await live.Tool(Read, "other");

        Assert.Equal(200, rest.Status);
        Assert.Contains("row:read", tool.Body);
        Assert.Equal([User, Other], live.Asked.Select(a => a.Principal.Subject));
        Assert.Equal(["jwtBearer", "oidc"], live.Asked.Select(a => a.Principal.Scheme));
        Assert.Equal((1, 1), (live.Scripts.Calls(Jwt), live.Scripts.Calls(Oidc)));
    }

    [Fact(DisplayName = "[SEC][UC-031] a subject that is not a GUID: REST [Authorize] and [RequirePermission] serve it "
        + "and ask about the text as sent, MCP tools that need a user refuse it and run nothing")]
    public async Task A_subject_that_is_not_a_guid()
    {
        await using var live = await StartAsync(o => o.Auth.Use(Provider(Jwt, "jwtBearer")));

        var authorized = await live.Get(Root + "authorized", "alice");
        var permitted = await live.Get(Root + "permitted", "alice");
        var mine = await live.Tool(Mine, "alice");
        var read = await live.Tool(Read, "alice");

        Assert.Equal((200, 200), (authorized.Status, permitted.Status));
        foreach (var tool in new[] { mine, read })
        {
            Assert.Contains("\"isError\":true", tool.Body);
            Assert.Contains("Unauthorized", tool.Body);
        }

        Assert.Equal(2, Ran);
        Assert.Equal([Alice + "|things.read"], live.Asked.Select(a => a.Asked));
    }

    [Theory(DisplayName = "[SEC][UC-031] a subject that is not a GUID does not serve a GUID-typed [CurrentUser] or a "
        + "model gate on REST: the request fails and nothing runs")]
    [InlineData("me")]
    [InlineData("parcels/3b2d1c0a-9f8e-4d7c-b6a5-948372615f0e")]
    public async Task The_guid_typed_sites_need_a_guid(string path)
    {
        await using var live = await StartAsync(o => o.Auth.Use(Provider(Jwt, "jwtBearer")));

        var refused = await live.Get(Root + path, "alice");
        var served = await live.Get(Root + path, "good");

        Assert.Equal(500, refused.Status);
        Assert.Equal(200, served.Status);
        Assert.Equal(1, Ran);
        Assert.Equal(path == "me" ? 0 : 1, Reached);
    }

    [Fact(DisplayName = "[UC-031] a SubjectClaim naming a claim that holds the user's GUID serves the MCP tool and the "
        + "GUID-typed [CurrentUser]")]
    public async Task A_configured_subject_claim_serves_the_guid_sites()
    {
        var options = new AspNetDelegationOptions { SubjectClaim = "uid" };
        await using var live = await StartAsync(o => o.Auth.Use(Provider(Jwt, "jwtBearer", options)));

        var tool = await live.Tool(Mine, "alice");
        var me = await live.Get(Root + "me", "alice");
        var refused = await live.Get(Root + "me", "good");

        Assert.Contains("row:mine", tool.Body);
        Assert.Equal((200, "ran:me:" + User), (me.Status, me.Body));
        Assert.Equal(401, refused.Status);
    }

    [Fact(DisplayName = "[UC-031] host-supplied descriptors for http bearer, oauth2 and openIdConnect are served in a "
        + "valid document")]
    public async Task The_descriptors_are_served()
    {
        var scopes = new Dictionary<string, string> { ["read"] = "read" };
        AuthSchemeDescriptor[] descriptors =
        [
            new("jwtBearer", OpenApiSecuritySchemeObject.Http("bearer", "JWT")),
            new("oauth", OpenApiSecuritySchemeObject.OAuth2(
                [new OAuthFlow(OAuthFlowKind.ClientCredentials, null, "https://id.example.com/token", scopes)])),
            new("oidc", OpenApiSecuritySchemeObject.OpenIdConnect("https://id.example.com/.well-known/oidc")),
        ];
        await using var live = await StartAsync(o =>
        {
            o.PublicBaseUrl = "https://api.example.com";
            foreach (var descriptor in descriptors) o.Auth.Use(new AspNetAuthenticationProvider(Jwt, descriptor));
        });
        var path = live.Services.GetRequiredService<ApiLiteOptions>().OpenApiPath;

        var document = await live.Client.GetStringAsync(path);

        Assert.Empty(OpenApiValidator.Validate(document).Findings);
        AssertDescribed(document);
    }

    private static void AssertDescribed(string document)
    {
        using var parsed = JsonDocument.Parse(document);
        var schemes = parsed.RootElement.GetProperty("components").GetProperty("securitySchemes");
        Assert.Equal(
            ["jwtBearer:http", "oauth:oauth2", "oidc:openIdConnect"],
            schemes.EnumerateObject().Select(s => s.Name + ":" + s.Value.GetProperty("type").GetString())
                .Order(StringComparer.Ordinal));
        var security = parsed.RootElement.GetProperty("paths").GetProperty(Root + "authorized").GetProperty("get")
            .GetProperty("security");
        Assert.Equal(
            ["jwtBearer", "oauth", "oidc"],
            security.EnumerateArray().SelectMany(e => e.EnumerateObject().Select(m => m.Name))
                .Order(StringComparer.Ordinal));
    }

    [Theory(DisplayName = "[SEC][UC-031] a started host refuses a delegated scheme with no handler, with or without "
        + "AddAuthentication")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_scheme_without_a_handler_is_refused(bool authentication)
    {
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => StartAsync(
            o => o.Auth.Use(Provider("saml", "saml")), authentication: authentication));

        foreach (var surface in new[] { "Rest", "Mcp" })
        {
            Assert.Contains(
                $"Auth.{surface} has a provider named 'saml' for the ASP.NET authentication scheme 'saml'",
                refused.Message);
        }
    }

    [Fact(DisplayName = "[SEC][UC-031] a succeeded result with a null principal is 401 and runs nothing")]
    public async Task A_null_principal_is_refused()
    {
        await using var live = await StartAsync(
            o => o.Auth.Use(Provider(Jwt, "jwtBearer")),
            services => services.AddSingleton<IAuthenticationService, FakeNullPrincipalService>());

        var rest = await live.Get(Root + "authorized", "good");

        Assert.Equal(401, rest.Status);
        Assert.Equal(0, Ran);
    }

    [Fact(DisplayName = "[UC-031] the credential kind follows the descriptor and blank options are refused")]
    public async Task The_descriptor_gives_the_credential_kind()
    {
        await using var live = await StartAsync(o => o.Auth.Use(Provider(Jwt, "jwtBearer")));
        (OpenApiSecuritySchemeObject Scheme, CredentialKind Kind)[] kinds =
        [
            (OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Cookie, "session"), CredentialKind.Session),
            (OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Header, "X-Key"), CredentialKind.ApiKey),
            (OpenApiSecuritySchemeObject.Http("basic"), CredentialKind.Basic),
            (OpenApiSecuritySchemeObject.Http("bearer"), CredentialKind.Bearer),
        ];

        foreach (var (scheme, kind) in kinds)
        {
            var provider = new AspNetAuthenticationProvider(Jwt, new AuthSchemeDescriptor("kind", scheme));
            var result = await live.Ask(provider, "good");

            Assert.Equal(kind, result.Principal!.CredentialKind);
        }

        Assert.Throws<ArgumentException>(() => new AspNetDelegationOptions { Claims = [" "] });
        Assert.Throws<ArgumentException>(() => new AspNetDelegationOptions { SubjectClaim = " " });
    }

    private static AspNetAuthenticationProvider Provider(
        string scheme, string name, AspNetDelegationOptions? options = null) =>
        new(scheme, new AuthSchemeDescriptor(name, OpenApiSecuritySchemeObject.Http("bearer")), options);
}
