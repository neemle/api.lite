namespace Neemle.ApiLite.Generator;

internal sealed record OperationCallModel(
    string ClassName, OperationCallModel.Target Controller, ApiGenerator.Action Action, string ResultType,
    Operation.RefusalMask? Mask)
{
    internal sealed record Target(string Type, EquatableArray<string> Dependencies);
}
