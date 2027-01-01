using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class OperationCallAnswer
{
    internal const string Type = "global::Neemle.ApiLite.CallResult";

    private static readonly CsExpression Error = Cs.Id("__e");

    internal static CsExpression Statuses => EndpointEmit.Global("Neemle.ApiLite.CallStatus");

    internal static CsStatement Refusal(CsExpression status, CsExpression text) => Result(status, "Text", text);

    internal static CsStatement Value(string resultType)
    {
        var write = McpToolEmit.Generic(
            EndpointEmit.Global("Neemle.ApiLite.JsonLiteHttp").Member("ToUtf8Json"),
            EndpointEmit.GlobalType(resultType));
        var written = write.Call(EndpointEmit.NotNull(Cs.Id("__o").Member("Value")));
        return Result(Statuses.Member("Ok"), "Value", written);
    }

    internal static CsStatement Failure(ApiLiteBindings bindings, Operation.RefusalMask? mask)
    {
        var kind = Result(Mapped(bindings.OutcomeErrorKind), "Text", Error.Member("Message"));
        var failed = McpToolEmit.Is(Cs.Id("__o").Member("Error"), McpToolEmit.Capture("__e"));
        var answers = mask is null ? new[] { kind } : new[] { Masked(bindings.OutcomeErrorKind, mask), kind };
        return Cs.If(failed, Cs.Body(answers));
    }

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
