using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.AuthFixtures.DelegationFixture;
using static Neemle.ApiLite.Tests.DelegationKit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class DelegationClaimsTests
{
    public static TheoryData<string[], string[]> Scopes => new()
    {
        { [], [] },
        { ["scope", "read write"], ["read", "write"] },
        { ["scope", "  read   write  "], ["read", "write"] },
        { ["scope", "read", "scope", "write"], ["read", "write"] },
        { ["scp", "read", "scp", "write"], ["read", "write"] },
        { ["scp", "read write"], ["read", "write"] },
        { ["scp", """["read","write"]"""], ["read", "write"] },
        { ["scp", """["read write","admin"]"""], ["read", "write", "admin"] },
        { ["scp", "[]"], [] },
        { [MappedScope, "read", MappedScope, "write"], ["read", "write"] },
        { [MappedScope, "read write"], ["read", "write"] },
        { [MappedScope, """["read","write"]"""], ["read", "write"] },
        { ["scope", "read write", "scp", "read", "scp", """["write"]""", MappedScope, "read"], ["read", "write"] },
        { [MappedScope, "third", "scp", "second", "scope", "first"], ["first", "second", "third"] },
        { ["scope", "read \t \n write", "scp", "\t"], ["read", "write"] },
        { ["scp", """["read","\t"," ","write"]"""], ["read", "write"] },
        { ["scope", "read Read"], ["read", "Read"] },
        { ["scope", """["literal"]"""], ["""["literal"]"""] },
        { ["Scope", "a", "SCP", "b", "scopes", "c", "permissions", "d"], [] },
    };

    public static TheoryData<string, string> Unreadable => new()
    {
        { "scp", """["read" """ },
        { "scp", "[read]" },
        { "scp", "[1]" },
        { "scp", """["read",null]""" },
        { "scp", """["read",{"a":1}]""" },
        { "scp", """["read",["write"]]""" },
        { "scp", """["read"] x""" },
        { "scp", """["\ud800"]""" },
        { "scp", new string('[', 80) + new string(']', 80) },
        { MappedScope, """["read",2]""" },
        { "aud", "[" },
        { "aud", "[true]" },
    };

    public static TheoryData<string[], string[]> Audiences => new()
    {
        { [], [] },
        { ["aud", "api://one"], ["api://one"] },
        { ["aud", "api://one", "aud", "api://two"], ["api://one", "api://two"] },
        { ["aud", """["api://one","api://two"]"""], ["api://one", "api://two"] },
        { ["aud", "api://one", "aud", """["api://one",""," "]""", "aud", " "], ["api://one"] },
        { ["aud", "two words"], ["two words"] },
        { ["AUD", "api://one"], [] },
    };

    [Theory(DisplayName = "[SEC][UC-031] scopes come from scope, scp and the mapped scp name, as space-delimited "
        + "values or a JSON array, merged in that order without duplicates or blank elements")]
    [MemberData(nameof(Scopes))]
    public async Task Scopes_are_merged(string[] claims, string[] scopes)
    {
        var result = await Claimed(WithSubject(claims));

        Assert.Equal(scopes, PrincipalOf(result).Scopes);
    }

    [Theory(DisplayName = "[SEC][UC-031] a value that starts a JSON array and is not an array of strings is Failed")]
    [MemberData(nameof(Unreadable))]
    public async Task An_unreadable_array_is_failed(string type, string value) =>
        Refused(await Claimed(("sub", User), (type, value)));

    [Theory(DisplayName = "[UC-031] audiences are every aud value, one string or a JSON array, blanks and duplicates "
        + "dropped, none when there is none")]
    [MemberData(nameof(Audiences))]
    public async Task Audiences_are_mapped(string[] claims, string[] audiences)
    {
        var result = await Claimed(WithSubject(claims));

        Assert.Equal(audiences, PrincipalOf(result).Audiences);
    }

    [Fact(DisplayName = "[SEC][UC-031] only allowlisted claim types reach the principal, and aud always does")]
    public async Task Only_allowlisted_claims_are_carried()
    {
        var claims = Enumerable.Range(1, 17).Select(i => ("claim" + i, "value" + i))
            .Concat([("sub", User), ("aud", """["api://one"]"""), ("Claim3", "other case")]).ToArray();
        Assert.Equal(20, claims.Length);
        var options = new AspNetDelegationOptions { Claims = ["claim3", "claim5", "absent"] };

        var principal = PrincipalOf(await Answered(FakeSchemeScripts.Success(Jwt, claims), options));

        Assert.Equal(["aud", "claim3", "claim5"], principal.Claims.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["value3"], principal.Claims["claim3"]);
        Assert.Equal(["""["api://one"]"""], principal.Claims["aud"]);
        Assert.Equal(["api://one"], principal.Audiences);
    }

    [Fact(DisplayName = "[SEC][UC-031] with no allowlist only aud is carried; blank values are dropped, values are "
        + "grouped by type as given, and a type with no value left is omitted")]
    public async Task The_claim_bag_holds_no_blank_entry()
    {
        (string, string)[] claims =
        [
            ("sub", User), ("role", "admin"), ("role", " "), ("role", "reader"), ("group", ""), ("aud", "a"),
        ];
        var options = new AspNetDelegationOptions { Claims = ["role", "group"] };

        var all = PrincipalOf(await Answered(FakeSchemeScripts.Success(Jwt, claims), options));
        var bare = PrincipalOf(await Claimed(claims));

        Assert.Equal(["aud", "role"], all.Claims.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["admin", "reader"], all.Claims["role"]);
        Assert.Equal(["aud"], bare.Claims.Keys);
    }

    [Fact(DisplayName = "[UC-031] the options hold a copy of the allowlist they were given")]
    public async Task The_allowlist_is_copied()
    {
        var given = new List<string> { "role" };
        var options = new AspNetDelegationOptions { Claims = given };
        given.Add("secret");

        var principal = PrincipalOf(await Answered(
            FakeSchemeScripts.Success(Jwt, ("sub", User), ("role", "r"), ("secret", "s")), options));

        Assert.Equal(["role"], options.Claims);
        Assert.Equal(["role"], principal.Claims.Keys);
    }

    [Fact(DisplayName = "[SEC][UC-031] an unauthenticated secondary identity contributes no subject, scope, audience "
        + "or claim; an authenticated one does")]
    public async Task Only_authenticated_identities_are_read()
    {
        var unsigned = new ClaimsIdentity(
            [new Claim("scope", "admin"), new Claim("aud", "api://forged"), new Claim("role", "root")]);
        var primary = FakeSchemeScripts.Identity(("sub", User), ("scope", "read"));
        var second = FakeSchemeScripts.Identity(("scope", "write"), ("role", "member"));
        var principal = new ClaimsPrincipal([primary, unsigned, second]);
        var options = new AspNetDelegationOptions { Claims = ["role"] };

        var mapped = PrincipalOf(await Answered(FakeSchemeScripts.Success(Jwt, principal), options));

        Assert.Equal(["read", "write"], mapped.Scopes);
        Assert.Empty(mapped.Audiences);
        Assert.Equal(["member"], mapped.Claims["role"]);
    }

    [Fact(DisplayName = "[SEC][UC-031] the tokens the handler saved in the authentication properties reach nothing "
        + "of the principal")]
    public async Task Saved_tokens_stay_in_the_properties()
    {
        const string token = "SENTINEL-SAVED-TOKEN-2f1c";
        var properties = new AuthenticationProperties();
        properties.StoreTokens([new AuthenticationToken { Name = "access_token", Value = token }]);
        var principal = new ClaimsPrincipal(FakeSchemeScripts.Identity(("sub", User)));
        var answer = AuthenticateResult.Success(new AuthenticationTicket(principal, properties, Jwt));
        var options = new AspNetDelegationOptions { Claims = ["access_token", ".Token.access_token"] };

        var mapped = PrincipalOf(await Answered(answer, options));

        Assert.Empty(mapped.Claims);
        Assert.Empty(mapped.Scopes);
        Assert.Equal(User, mapped.Subject);
    }

    [Fact(DisplayName = "[SEC][UC-031] signature, expiry, issuer and audience validation are the handler's: a success "
        + "with a past exp and a foreign iss and aud is Authenticated, the audiences as sent")]
    public async Task What_the_handler_accepts_is_accepted()
    {
        var result = await Claimed(
            ("sub", User), ("exp", "946684800"), ("iss", "https://elsewhere.example.com"), ("aud", "api://other"));

        Assert.Equal(["api://other"], PrincipalOf(result).Audiences);
    }

    private static (string, string)[] WithSubject(string[] flat) =>
        [("sub", User), .. flat.Chunk(2).Select(pair => (pair[0], pair[1]))];
}
