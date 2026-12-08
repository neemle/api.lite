namespace Neemle.ApiLite.Tests.OpenApiValidity;

public sealed record OpenApiFinding(string Rule, string Path, string Message)
{
    public override string ToString() => $"{Path}: {Message} [{OpenApiRules.Section(Rule)}]";
}
