using System.Reflection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthModelSecretTests
{
    private const string Sentinel = "sentinel-credential-9f3a7c1e";

    private static readonly Type[] ModelTypes =
    [
        typeof(AuthPrincipal), typeof(AuthChallenge), typeof(AuthResult), typeof(AuthResultKind),
        typeof(CredentialKind),
    ];

    private static string[] MemberNames(Type type) => type
        .GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Where(m => m is not ConstructorInfo && !(m is MethodBase { IsSpecialName: true }))
        .Select(m => m.Name)
        .Order()
        .ToArray();

    [Fact(DisplayName = "[SEC][UC-033] the members of AuthPrincipal are the closed set, none can hold credential text")]
    public void The_principal_has_the_closed_member_set()
    {
        Assert.Equal(
            ["Audiences", "Claims", "CredentialId", "CredentialKind", "Scheme", "Scopes", "Subject"],
            MemberNames(typeof(AuthPrincipal)));
    }

    [Fact(DisplayName = "[SEC][UC-033] the members of AuthChallenge are the closed set, none can hold credential text")]
    public void The_challenge_has_the_closed_member_set()
    {
        Assert.Equal(
            ["Error", "ErrorDescription", "Realm", "Render", "ResourceMetadata", "Scheme", "Scope"],
            MemberNames(typeof(AuthChallenge)));
    }

    [Fact(DisplayName = "[SEC][UC-033] the members of AuthResult are the closed set, none can hold credential text")]
    public void The_result_has_the_closed_member_set()
    {
        Assert.Equal(
            [
                "Anonymous", "Authenticated", "Challenge", "ChallengeToSend", "Failed", "IsTerminal", "Kind",
                "Principal",
            ],
            MemberNames(typeof(AuthResult)));
    }

    [Fact(DisplayName = "[SEC][UC-033] the only members that mention a credential are the kind and the non-secret id")]
    public void Only_the_kind_and_the_id_mention_a_credential()
    {
        var names = ModelTypes.SelectMany(MemberNames).Where(n => n.Contains("Credential", StringComparison.Ordinal));

        Assert.Equal(["CredentialId", "CredentialKind"], names.Order().ToArray());
        string[] forbidden = ["secret", "password", "token", "passcode", "raw", "apikey", "bearer", "authorization"];
        var offending = ModelTypes.Where(t => t.IsClass).SelectMany(MemberNames)
            .Where(n => forbidden.Any(f => n.Contains(f, StringComparison.OrdinalIgnoreCase)));
        Assert.Empty(offending);
    }

    [Fact(DisplayName = "[SEC][UC-033] no property of a model type is typed as raw bytes, chars or a secure string")]
    public void No_property_can_hold_raw_secret_material()
    {
        Type[] raw =
        [
            typeof(byte[]), typeof(char[]), typeof(ReadOnlyMemory<byte>), typeof(ReadOnlyMemory<char>), typeof(object),
        ];
        var properties = ModelTypes.SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance));

        Assert.DoesNotContain(properties, p => raw.Contains(p.PropertyType));
    }

    [Fact(DisplayName = "[SEC][UC-033] no text of a model value contains a presented credential")]
    public void No_text_of_a_model_value_contains_a_presented_credential()
    {
        var principal = new AuthPrincipal("user-1", "pat", CredentialKind.Pat)
        {
            CredentialId = "id-1",
            Scopes = ["read"],
            Audiences = ["https://api.example/mcp"],
            Claims = new Dictionary<string, IReadOnlyList<string>> { ["role"] = ["a"] },
        };
        var challenge = new AuthChallenge("Bearer") { Realm = "r", Error = "invalid_token", Scope = "read" };
        var results = new[]
        {
            AuthResult.Authenticated(principal),
            AuthResult.Anonymous(),
            AuthResult.Challenge(challenge),
            AuthResult.Failed(),
            AuthResult.OfUndefinedKind(99),
        };

        var texts = new List<string> { principal.ToString()!, challenge.ToString()!, challenge.Render() };
        texts.AddRange(results.Select(r => r.ToString()!));
        texts.AddRange(results.SelectMany(StringValues));
        Assert.All(texts, t => Assert.DoesNotContain(Sentinel, t));
        Assert.Empty(StringValues(AuthResult.Failed()));
    }

    [Fact(DisplayName = "[SEC][UC-033] AuthResult.Failed holds no string member at all")]
    public void Failed_holds_no_string_member()
    {
        var typed = typeof(AuthResult).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.PropertyType == typeof(string));

        Assert.Empty(typed);
        Assert.Null(AuthResult.Failed().Principal);
        Assert.Null(AuthResult.Failed().ChallengeToSend);
    }

    [Fact(DisplayName = "[UC-029] AuthChallenge has no Status member and no 403 constant anywhere in the model")]
    public void The_challenge_is_401_only()
    {
        Assert.DoesNotContain(
            MemberNames(typeof(AuthChallenge)),
            n => n.Contains("Status", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            typeof(AuthChallenge).GetProperties(BindingFlags.Public | BindingFlags.Instance),
            p => p.PropertyType == typeof(int) || p.PropertyType == typeof(System.Net.HttpStatusCode));
        var constants = ModelTypes
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            .Where(f => f.IsLiteral)
            .Select(f => Convert.ToInt32(f.GetRawConstantValue(), System.Globalization.CultureInfo.InvariantCulture));
        Assert.DoesNotContain(403, constants);
        Assert.DoesNotContain("403", new AuthChallenge("Bearer") { Error = "invalid_token" }.Render());
    }

    private static IEnumerable<string> StringValues(AuthResult result) => typeof(AuthResult)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.PropertyType == typeof(string))
        .Select(p => (string?)p.GetValue(result))
        .OfType<string>();
}
