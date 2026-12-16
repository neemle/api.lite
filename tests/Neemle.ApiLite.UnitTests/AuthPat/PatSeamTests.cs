using System.Reflection;
using Microsoft.AspNetCore.Http;
using Xunit;
using static Neemle.ApiLite.Tests.PatKit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PatSeamTests
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
        | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private sealed class CustomKindProvider : IAuthenticationProvider
    {
        public string Name => "custom";

        public AuthSchemeDescriptor Descriptor { get; } = new("custom", OpenApiSecuritySchemeObject.Http("bearer"));

        public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken) =>
            Task.FromResult(AuthResult.Authenticated(new AuthPrincipal("someone", Name, CredentialKind.Pat)));
    }

    private sealed class Mapper : IPatMapper<string>
    {
        public PatMapping<string>? From(AuthPrincipal principal) =>
            principal.Subject == "mapped" ? new PatMapping<string>(principal.Subject, "the pat") : null;
    }

    private static bool IsPatProvider(ApiLiteOptions options, AuthPrincipal principal) =>
        options.Auth.Mcp.Entries.Single(entry => entry.Provider.Name == principal.Scheme).Provider
            is IPatCredentialProvider;

    [Fact(DisplayName = "[UC-031] [APIL-135 AC10] IPatMapper<TPat> is a public interface over a class-constrained "
        + "TPat with exactly one member, From(AuthPrincipal) returning PatMapping<TPat>?")]
    public void The_mapper_has_exactly_its_member()
    {
        var type = typeof(IPatMapper<>);
        var argument = type.GetGenericArguments().Single();
        var member = Assert.Single(type.GetMembers(Declared));

        Assert.True(type.IsInterface);
        Assert.True(type.IsPublic);
        Assert.Equal(GenericParameterAttributes.ReferenceTypeConstraint, argument.GenericParameterAttributes);
        Assert.Equal("From", member.Name);
        var method = Assert.IsAssignableFrom<MethodInfo>(member);
        Assert.Equal(typeof(PatMapping<>).MakeGenericType(argument), Nullable.GetUnderlyingType(method.ReturnType));
        var parameter = Assert.Single(method.GetParameters());
        Assert.Equal(typeof(AuthPrincipal), parameter.ParameterType);
        Assert.Equal("principal", parameter.Name);
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC10] PatMapping<TPat> is a public readonly record struct whose data "
        + "members are exactly Subject (string) and Pat (TPat)")]
    public void The_mapping_has_exactly_its_members()
    {
        var type = typeof(PatMapping<>);
        var data = type.GetProperties(Declared).Select(p => (p.Name, p.PropertyType.Name)).Order().ToArray();
        var constructor = Assert.Single(type.GetConstructors(), c => c.GetParameters().Length == 2);

        Assert.True(type.IsValueType);
        Assert.True(type.IsPublic);
        Assert.Contains(type.GetCustomAttributes(), a => a.GetType().Name == "IsReadOnlyAttribute");
        Assert.Equal([("Pat", "TPat"), ("Subject", "String")], data);
        Assert.Equal(["Subject", "Pat"], constructor.GetParameters().Select(p => p.Name));
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC10] a mapper answers the PAT object together with the subject it was "
        + "resolved for, or null for no PAT")]
    public void A_mapper_answers_with_its_subject()
    {
        IPatMapper<string> mapper = new Mapper();

        var found = mapper.From(new AuthPrincipal("mapped", "pat", CredentialKind.Pat));
        var none = mapper.From(new AuthPrincipal("other", "pat", CredentialKind.Pat));

        Assert.Equal(new PatMapping<string>("mapped", "the pat"), found);
        Assert.Equal("mapped", found!.Value.Subject);
        Assert.Equal("the pat", found.Value.Pat);
        Assert.Null(none);
    }

    [Fact(DisplayName = "[UC-031] [APIL-135 AC10] IPatCredentialProvider is a public marker interface with no member")]
    public void The_marker_has_no_member()
    {
        var type = typeof(IPatCredentialProvider);

        Assert.True(type.IsInterface);
        Assert.True(type.IsPublic);
        Assert.Empty(type.GetMembers(Declared));
        Assert.Empty(type.GetInterfaces());
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC10] only PatAuthenticationProvider implements "
        + "IPatCredentialProvider, in every type of the runtime assembly")]
    public void Only_the_pat_provider_implements_the_marker()
    {
        var implementers = typeof(IPatCredentialProvider).Assembly.GetTypes()
            .Where(t => !t.IsInterface && typeof(IPatCredentialProvider).IsAssignableFrom(t));

        Assert.Equal([typeof(PatAuthenticationProvider)], implementers);
    }

    [Fact(DisplayName = "[SEC][UC-031] [APIL-135 AC10] a custom provider that returns CredentialKind Pat does not "
        + "implement the marker, so the registry entry of its principal's scheme is not a PAT provider")]
    public async Task A_custom_provider_with_the_pat_kind_is_not_a_pat_provider()
    {
        var custom = new CustomKindProvider();
        var pat = Provider(PatLookups.Accepting());
        var options = new ApiLiteOptions();
        options.Auth.Mcp.Use(custom);
        options.Auth.Mcp.Use(pat);

        var fromCustom = (await custom.AuthenticateAsync(Context(), CancellationToken.None)).Principal!;
        var fromPat = (await Bearing(PatLookups.Accepting(), "tok-1")).Principal!;

        Assert.Equal(CredentialKind.Pat, fromCustom.CredentialKind);
        Assert.IsNotAssignableFrom<IPatCredentialProvider>(custom);
        Assert.False(IsPatProvider(options, fromCustom));
        Assert.IsAssignableFrom<IPatCredentialProvider>(pat);
        Assert.True(IsPatProvider(options, fromPat));
    }
}
