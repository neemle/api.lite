using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

// The CallResult an operation call returns: a refusal, the value, or what the action's failure maps to.
internal static class OperationCallAnswer
{
    internal const string Type = "global::Neemle.ApiLite.CallResult";

    private static readonly CsExpression Error = Cs.Id("__e");

    // The CallStatus of the runtime, whose members are written by name where they are used.
    internal static CsExpression Statuses => EndpointEmit.Global("Neemle.ApiLite.CallStatus");

    internal static CsStatement Refusal(CsExpression status, CsExpression text) => Result(status, "Text", text);

    // The value as the bytes REST sends: the codec REST's result writes with, for the same type.
    internal static CsStatement Value(string resultType)
    {
        var write = McpToolEmit.Generic(
            EndpointEmit.Global("Neemle.ApiLite.JsonLiteHttp").Member("ToUtf8Json"),
            EndpointEmit.GlobalType(resultType));
        var written = write.Call(EndpointEmit.NotNull(Cs.Id("__o").Member("Value")));
        return Result(Statuses.Member("Ok"), "Value", written);
    }

    // A failure of the action: its kind and its message, on a masked action read through the mask.
    internal static CsStatement Failure(ApiLiteBindings bindings, Operation.RefusalMask? mask)
    {
        var kind = Result(Mapped(bindings.OutcomeErrorKind), "Text", Error.Member("Message"));
        var failed = McpToolEmit.Is(Cs.Id("__o").Member("Error"), McpToolEmit.Capture("__e"));
        var answers = mask is null ? new[] { kind } : new[] { Masked(bindings.OutcomeErrorKind, mask), kind };
        return Cs.If(failed, Cs.Body(answers));
    }

    // UC-058 S8, as the MCP tool of the action answers: NotFound and Forbidden become NotFound with the mask, or with
    // the entry mask where the action answered with it. A published refusal passes through with its own kind.
    private static CsStatement Masked(string kinds, Operation.RefusalMask mask)
    {
        var kind = EndpointEmit.Global(kinds);
        var hidden = McpToolEmit.Is(Error.Member("Kind"), Cs.OrPattern(
            Cs.ConstantPattern(kind.Member("NotFound")), Cs.ConstantPattern(kind.Member("Forbidden"))));
        if (mask.PublishedRefusals.Count > 0)
        {
            var published = McpToolEmit.AnyOf(mask.PublishedRefusals.Select(x => Cs.ConstantPattern(Cs.Literal(x))));
            hidden = Cs.Binary(CsOperator.AndAlso, hidden, McpToolEmit.IsNot(Error.Member("Message"), published));
        }

        return Cs.If(hidden, Cs.Body(Refusal(Statuses.Member("NotFound"), MaskedText(mask))));
    }

    private static CsExpression MaskedText(Operation.RefusalMask mask) => mask.EntryMask.Length == 0
        ? Cs.Literal(mask.Mask)
        : McpToolEmit.Conditional(
            McpToolEmit.Is(Error.Member("Message"), Cs.ConstantPattern(Cs.Literal(mask.EntryMask))),
            Error.Member("Message"), Cs.Literal(mask.Mask));

    // The kinds of the bound outcome, mapped as ApiHelpers.StatusOf maps them: any other is a bad request.
    private static CsExpression Mapped(string kinds)
    {
        var kind = EndpointEmit.Global(kinds);
        return Cs.SwitchExpression(Error.Member("Kind"), new[]
        {
            Cs.Arm(Cs.ConstantPattern(kind.Member("NotFound")), Statuses.Member("NotFound")),
            Cs.Arm(Cs.ConstantPattern(kind.Member("Forbidden")), Statuses.Member("Forbidden")),
            Cs.Arm(Cs.ConstantPattern(kind.Member("Conflict")), Statuses.Member("Conflict")),
            Cs.Arm(Cs.DiscardPattern(), Statuses.Member("BadRequest")),
        });
    }

    private static CsStatement Result(CsExpression status, string member, CsExpression value) =>
        Cs.Return(McpToolEmit.New(EndpointEmit.GlobalType("Neemle.ApiLite.CallResult"), status) with
        {
            Initializer = McpToolEmit.Initializer(Cs.Assign(Cs.Id(member), value)),
        });
}
