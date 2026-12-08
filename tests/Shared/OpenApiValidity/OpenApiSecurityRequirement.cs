namespace Neemle.ApiLite.Tests.OpenApiValidity;

public sealed record OpenApiSecurityRequirement(IReadOnlyDictionary<string, IReadOnlyList<string>> Schemes);
