namespace Neemle.ApiLite.Generator;

internal sealed record OperationCallModel(
    string ClassName, OperationCallModel.Target Action, bool Authorize, string ResultType, Operation.RefusalMask? Mask)
{
    internal sealed record Target(
        string Controller, EquatableArray<string> Dependencies, string Method, int Tokens);
}
