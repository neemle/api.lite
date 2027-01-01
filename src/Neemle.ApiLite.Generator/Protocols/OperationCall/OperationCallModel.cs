namespace Neemle.ApiLite.Generator;

// What the operation call of one marked action is written from: names and texts only, no symbol. ClassName is the
// generated class, the same for every protocol that marks the action, so a protocol names its call by it. ResultType
// is the T of the action's Task<Outcome<T>>. Mask is the action's [McpTool] mask, none where it declares no wording.
internal sealed record OperationCallModel(
    string ClassName, OperationCallModel.Target Action, bool Authorize, string ResultType, Operation.RefusalMask? Mask)
{
    // The controller with what its constructor takes, the action on it, and how many CancellationToken parameters the
    // action has: each is handed the call's token.
    internal sealed record Target(
        string Controller, EquatableArray<string> Dependencies, string Method, int Tokens);
}
