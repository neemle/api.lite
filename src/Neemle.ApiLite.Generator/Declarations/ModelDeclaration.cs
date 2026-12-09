namespace Neemle.ApiLite.Generator;

internal sealed record ModelDeclaration(
    string Token, string IdType, string Service, string? Parent, ModelMethods Methods);
