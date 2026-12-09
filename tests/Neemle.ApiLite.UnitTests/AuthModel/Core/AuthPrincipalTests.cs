using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthPrincipalTests
{
    private static AuthPrincipal Minimal() => new("user-1", "bearer", CredentialKind.Bearer);

    private static AuthPrincipal Lists(IReadOnlyList<string> scopes, IReadOnlyList<string> audiences) =>
        new("u", "s", CredentialKind.Pat) { Scopes = scopes, Audiences = audiences };

    [Fact(DisplayName = "[UC-029] a principal exposes the subject, the scheme, the kind and the optional members")]
    public void A_principal_exposes_every_member()
    {
        var principal = new AuthPrincipal("user-42", "pat", CredentialKind.Pat)
        {
            CredentialId = "token-id-7",
            Scopes = ["read", "write", "admin"],
            Audiences = ["https://api.example/a", "https://api.example/b", "https://api.example/c"],
            Claims = new Dictionary<string, IReadOnlyList<string>> { ["role"] = ["x", "y", "z"] },
        };

        Assert.Equal("user-42", principal.Subject);
        Assert.Equal("pat", principal.Scheme);
        Assert.Equal(CredentialKind.Pat, principal.CredentialKind);
        Assert.Equal("token-id-7", principal.CredentialId);
        Assert.Equal(["read", "write", "admin"], principal.Scopes);
        Assert.Equal(["https://api.example/a", "https://api.example/b", "https://api.example/c"], principal.Audiences);
        Assert.Equal(["x", "y", "z"], principal.Claims["role"]);
    }

    [Fact(DisplayName = "[UC-029] a principal with nothing optional has no credential id and empty read-only lists")]
    public void A_minimal_principal_has_empty_read_only_members()
    {
        var principal = Minimal();

        Assert.Null(principal.CredentialId);
        Assert.Empty(principal.Scopes);
        Assert.Empty(principal.Audiences);
        Assert.Empty(principal.Claims);
        Assert.True(((IList<string>)principal.Scopes).IsReadOnly);
        Assert.True(((IList<string>)principal.Audiences).IsReadOnly);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)principal.Scopes).Add("x"));
        Assert.True(((IDictionary<string, IReadOnlyList<string>>)principal.Claims).IsReadOnly);
    }

    [Theory(DisplayName = "[UC-029] an empty or whitespace subject is refused")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t\r\n")]
    public void A_blank_subject_is_refused(string subject)
    {
        Assert.Throws<ArgumentException>(() => new AuthPrincipal(subject, "bearer", CredentialKind.Bearer));
    }

    [Fact(DisplayName = "[UC-029] a null subject or scheme is refused")]
    public void A_null_subject_or_scheme_is_refused()
    {
        Assert.ThrowsAny<ArgumentException>(() => new AuthPrincipal(null!, "bearer", CredentialKind.Bearer));
        Assert.ThrowsAny<ArgumentException>(() => new AuthPrincipal("u", null!, CredentialKind.Bearer));
    }

    [Theory(DisplayName = "[UC-029] an empty or whitespace scheme is refused")]
    [InlineData("")]
    [InlineData("  ")]
    public void A_blank_scheme_is_refused(string scheme)
    {
        Assert.Throws<ArgumentException>(() => new AuthPrincipal("u", scheme, CredentialKind.Bearer));
    }

    [Theory(DisplayName = "[UC-029] an undefined credential kind is refused, every defined one is accepted")]
    [InlineData(0, false)]
    [InlineData(7, false)]
    [InlineData(8, false)]
    [InlineData(-1, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(5, true)]
    [InlineData(6, true)]
    public void An_undefined_credential_kind_is_refused(int kind, bool accepted)
    {
        if (accepted)
        {
            Assert.Equal((CredentialKind)kind, new AuthPrincipal("u", "s", (CredentialKind)kind).CredentialKind);
            return;
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => new AuthPrincipal("u", "s", (CredentialKind)kind));
    }

    [Theory(DisplayName = "[UC-029] a blank credential id is refused, a null one is accepted")]
    [InlineData("")]
    [InlineData(" ")]
    public void A_blank_credential_id_is_refused(string id)
    {
        Assert.Throws<ArgumentException>(() => new AuthPrincipal("u", "s", CredentialKind.Pat) { CredentialId = id });
        Assert.Null(new AuthPrincipal("u", "s", CredentialKind.Pat) { CredentialId = null }.CredentialId);
    }

    [Fact(DisplayName = "[UC-029] scopes and audiences are private copies: changing the source list changes nothing")]
    public void Scopes_and_audiences_are_private_copies_of_a_list()
    {
        var scopes = new List<string> { "read", "write", "admin" };
        var audiences = new List<string> { "a1", "a2", "a3" };
        var principal = new AuthPrincipal("u", "s", CredentialKind.Bearer) { Scopes = scopes, Audiences = audiences };

        scopes[0] = "changed";
        scopes.Add("extra");
        audiences.RemoveAt(1);
        audiences.Add("extra");

        Assert.Equal(["read", "write", "admin"], principal.Scopes);
        Assert.Equal(["a1", "a2", "a3"], principal.Audiences);
        scopes.Clear();
        audiences.Clear();
        Assert.Equal(3, principal.Scopes.Count);
        Assert.Equal(3, principal.Audiences.Count);
    }

    [Fact(DisplayName = "[UC-029] scopes and audiences are private copies of an array too")]
    public void Scopes_and_audiences_are_private_copies_of_an_array()
    {
        var scopes = new[] { "read", "write", "admin" };
        var audiences = new[] { "a1", "a2", "a3" };
        var principal = new AuthPrincipal("u", "s", CredentialKind.Bearer) { Scopes = scopes, Audiences = audiences };

        scopes[0] = "changed";
        scopes[2] = "changed";
        audiences[1] = "changed";

        Assert.Equal(["read", "write", "admin"], principal.Scopes);
        Assert.Equal(["a1", "a2", "a3"], principal.Audiences);
    }

    [Fact(DisplayName = "[UC-029] the scopes and audiences a principal returns cannot be changed through a cast")]
    public void The_returned_lists_cannot_be_changed_through_a_cast()
    {
        var principal = new AuthPrincipal("u", "s", CredentialKind.Bearer)
        {
            Scopes = ["read", "write", "admin"],
            Audiences = ["a1", "a2", "a3"],
        };

        Assert.Throws<NotSupportedException>(() => ((IList<string>)principal.Scopes)[0] = "changed");
        Assert.Throws<NotSupportedException>(() => ((IList<string>)principal.Scopes).Add("extra"));
        Assert.Throws<NotSupportedException>(() => ((IList<string>)principal.Audiences)[2] = "changed");
        Assert.Throws<NotSupportedException>(() => ((IList<string>)principal.Audiences).Clear());
        Assert.IsNotType<string[]>(principal.Scopes);
        Assert.Equal(["read", "write", "admin"], principal.Scopes);
    }

    [Fact(DisplayName = "[UC-029] the order of scopes and audiences is kept")]
    public void The_order_is_kept()
    {
        var principal = new AuthPrincipal("u", "s", CredentialKind.Bearer)
        {
            Scopes = ["z", "a", "m"],
            Audiences = ["y", "b", "n"],
        };

        Assert.Equal(["z", "a", "m"], principal.Scopes);
        Assert.Equal(["y", "b", "n"], principal.Audiences);
    }

    [Fact(DisplayName = "[UC-029] a null list is refused, and so is a null or blank entry")]
    public void A_null_list_or_a_null_or_blank_entry_is_refused()
    {
        Assert.Throws<ArgumentNullException>(() => Lists(null!, ["ok"]));
        Assert.Throws<ArgumentNullException>(() => Lists(["ok"], null!));
        Assert.Throws<ArgumentException>(() => Lists(["a", null!, "c"], ["ok"]));
        Assert.Throws<ArgumentException>(() => Lists(["a", "b", ""], ["ok"]));
        Assert.Throws<ArgumentException>(() => Lists(["ok"], [" ", "b", "c"]));
    }

    [Fact(DisplayName = "[UC-029] the claim bag is a deep private copy of its source")]
    public void The_claim_bag_is_a_deep_private_copy()
    {
        var roles = new List<string> { "r1", "r2", "r3" };
        var groups = new List<string> { "g1", "g2", "g3" };
        var source = new Dictionary<string, IReadOnlyList<string>>
        {
            ["roles"] = roles,
            ["groups"] = groups,
            ["empty"] = [],
        };
        var principal = new AuthPrincipal("u", "s", CredentialKind.Bearer) { Claims = source };

        roles[0] = "changed";
        roles.Add("extra");
        groups.Clear();
        source["added"] = ["x"];
        source.Remove("empty");

        Assert.Equal(3, principal.Claims.Count);
        Assert.Equal(["r1", "r2", "r3"], principal.Claims["roles"]);
        Assert.Equal(["g1", "g2", "g3"], principal.Claims["groups"]);
        Assert.Empty(principal.Claims["empty"]);
        Assert.False(principal.Claims.ContainsKey("added"));
    }

    [Fact(DisplayName = "[UC-029] the claim bag cannot be changed through a cast, its keys are case-sensitive")]
    public void The_returned_claim_bag_cannot_be_changed_through_a_cast()
    {
        var principal = new AuthPrincipal("u", "s", CredentialKind.Bearer)
        {
            Claims = new Dictionary<string, IReadOnlyList<string>> { ["Role"] = ["a", "b", "c"], ["role"] = ["d"] },
        };

        var bag = (IDictionary<string, IReadOnlyList<string>>)principal.Claims;
        Assert.Throws<NotSupportedException>(() => bag.Add("x", ["y"]));
        Assert.Throws<NotSupportedException>(() => bag.Remove("Role"));
        Assert.Throws<NotSupportedException>(() => ((IList<string>)principal.Claims["Role"])[1] = "changed");
        Assert.Equal(["a", "b", "c"], principal.Claims["Role"]);
        Assert.Equal(["d"], principal.Claims["role"]);
    }

    [Fact(DisplayName = "[UC-029] a null claim bag, a blank claim name, a null list and a blank value are refused")]
    public void A_malformed_claim_bag_is_refused()
    {
        Assert.Throws<ArgumentNullException>(() => new AuthPrincipal("u", "s", CredentialKind.Pat) { Claims = null! });
        Assert.Throws<ArgumentException>(() => new AuthPrincipal("u", "s", CredentialKind.Bearer)
        {
            Claims = new Dictionary<string, IReadOnlyList<string>> { ["ok"] = ["a"], [" "] = ["b"] },
        });
        Assert.Throws<ArgumentNullException>(() => new AuthPrincipal("u", "s", CredentialKind.Bearer)
        {
            Claims = new Dictionary<string, IReadOnlyList<string>> { ["ok"] = ["a"], ["bad"] = null! },
        });
        Assert.Throws<ArgumentException>(() => new AuthPrincipal("u", "s", CredentialKind.Bearer)
        {
            Claims = new Dictionary<string, IReadOnlyList<string>> { ["ok"] = ["a"], ["bad"] = ["b", ""] },
        });
    }

    [Fact(DisplayName = "[UC-029] two principals built from one source list do not share state")]
    public void Two_principals_do_not_share_state()
    {
        var source = new List<string> { "a", "b", "c" };
        var first = new AuthPrincipal("u1", "s", CredentialKind.Bearer) { Scopes = source };
        source[0] = "changed";
        var second = new AuthPrincipal("u2", "s", CredentialKind.Bearer) { Scopes = source };

        Assert.Equal(["a", "b", "c"], first.Scopes);
        Assert.Equal(["changed", "b", "c"], second.Scopes);
    }
}
