namespace Neemle.ApiLite.Generator;

internal sealed record ValidationRule(
    string Kind, string Member, string Wire, EquatableArray<string> Args, string Template, string Code);
