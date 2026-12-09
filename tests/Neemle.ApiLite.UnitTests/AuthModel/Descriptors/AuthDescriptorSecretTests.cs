using System.Reflection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthDescriptorSecretTests
{
    private const string Sentinel = "sentinel-secret-4b7d2e9a";

    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
        | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Type[] NewTypes =
    [
        typeof(AuthSchemeDescriptor), typeof(OpenApiSecuritySchemeObject), typeof(OAuthFlow),
        typeof(ResourceMetadata), typeof(AuthSchemeKind), typeof(AuthParameterLocation), typeof(OAuthFlowKind),
        typeof(AuthDescriptorText),
    ];

    private static string[] PropertyNames(Type type) => type
        .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
        .Select(p => p.Name)
        .Order(StringComparer.Ordinal)
        .ToArray();

    private static MemberInfo[] SecretSoundingMembers()
    {
        string[] words = ["secret", "password", "key", "credential"];
        return NewTypes
            .SelectMany(t => t.GetMembers(Declared))
            .Where(m => words.Any(w => m.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(m => $"{m.DeclaringType!.Name}.{m.Name}", StringComparer.Ordinal)
            .ToArray();
    }

    [Fact(DisplayName = "[SEC][UC-033] only the names of a scheme kind and of two flow kinds sound like a secret")]
    public void Only_the_names_of_the_kinds_sound_like_a_secret()
    {
        var members = SecretSoundingMembers();

        Assert.Equal(
            [
                "AuthSchemeKind.ApiKey", "OAuthFlowKind.ClientCredentials", "OAuthFlowKind.Password",
                "OpenApiSecuritySchemeObject.ApiKey",
            ],
            members.Select(m => $"{m.DeclaringType!.Name}.{m.Name}"));
        Assert.All(members, m => Assert.True(m is FieldInfo { IsLiteral: true } or MethodInfo { IsStatic: true }));
    }

    [Theory(DisplayName = "[SEC][UC-033] the properties of a new type are the closed set, none holds a secret")]
    [InlineData(typeof(AuthSchemeDescriptor), "Kind,Name,ResourceMetadata,SecurityScheme")]
    [InlineData(
        typeof(OpenApiSecuritySchemeObject),
        "BearerFormat,Flows,Kind,Location,OpenIdConnectUrl,ParameterName,Scheme")]
    [InlineData(typeof(OAuthFlow), "AuthorizationUrl,Kind,RefreshUrl,Scopes,TokenUrl")]
    [InlineData(typeof(ResourceMetadata), "AuthorizationServers,ScopesSupported")]
    public void The_properties_are_the_closed_set(Type type, string expected)
    {
        Assert.Equal(expected.Split(','), PropertyNames(type));
        Assert.Empty(type.GetFields(BindingFlags.Public | BindingFlags.Instance));
    }

    [Fact(DisplayName = "[SEC][UC-033] a URL carrying a password is refused and the refusal does not repeat it")]
    public void A_password_in_a_url_is_refused_and_not_repeated()
    {
        var url = $"https://client:{Sentinel}@as.example/token";
        var good = "https://as.example/token";
        var scopes = new Dictionary<string, string>();
        Action[] inputs =
        [
            () => OpenApiSecuritySchemeObject.OpenIdConnect(url),
            () => new OAuthFlow(OAuthFlowKind.Implicit, url, null, scopes),
            () => new OAuthFlow(OAuthFlowKind.Password, null, url, scopes),
            () => new OAuthFlow(OAuthFlowKind.Password, null, good, scopes) { RefreshUrl = url },
            () => new ResourceMetadata { AuthorizationServers = [good, good, url] },
        ];

        Assert.All(inputs, input =>
        {
            var refusal = Assert.Throws<ArgumentException>(input);
            Assert.DoesNotContain(Sentinel, refusal.ToString(), StringComparison.Ordinal);
        });
    }
}
