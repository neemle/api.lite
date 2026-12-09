namespace Neemle.ApiLite;

public sealed class AuthSchemeDescriptor
{
    public AuthSchemeDescriptor(string name, OpenApiSecuritySchemeObject securityScheme)
    {
        Name = AuthDescriptorText.SchemeName(name, nameof(name));
        ArgumentNullException.ThrowIfNull(securityScheme);
        SecurityScheme = securityScheme;
    }

    public string Name { get; }

    public OpenApiSecuritySchemeObject SecurityScheme { get; }

    public AuthSchemeKind Kind => SecurityScheme.Kind;

    public ResourceMetadata? ResourceMetadata { get; init; }
}
