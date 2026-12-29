namespace Neemle.ApiLite.Generator;

internal sealed record Operation(
    string Name, string Verb, string RawRoute, string Route, EquatableArray<string> Tokens,
    EquatableArray<Operation.Parameter> Parameters, Operation.Result Returns, ActionSecurity.Security Security,
    Operation.RefusalMask? Refusals, Microsoft.CodeAnalysis.ITypeSymbol? Returned = null)
{
    internal sealed record Parameter(
        string Name, string Type, ParameterRole Role, string? QueryType, bool Optional, ApiParamDoc? Doc);

    internal sealed record Result(string Type, string? Carrier, string? OkTypeName, string? OkType, bool OkStatus);

    internal sealed record RefusalMask(string Mask, string EntryMask, EquatableArray<string> PublishedRefusals);
}
