using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class OperationCallAnswer
{
    private const string TypeName = "Neemle.ApiLite.CallResult";

    internal const string Type = "global::" + TypeName;

    private const string Captured = "__call__error";

    private static readonly CsExpression Error = Cs.Id(Captured);

    internal static CsExpression Statuses => EndpointEmit.Global("Neemle.ApiLite.CallStatus");

    internal static CsStatement Refusal(CsExpression status, CsExpression text) => Result(status, "Text", text);

    internal static CsStatement BadRequest(string text) => Refusal(Statuses.Member("BadRequest"), Cs.Literal(text));

    internal static CsStatement Unauthenticated =>
        Refusal(Statuses.Member("Unauthenticated"), Helpers.Member("UnauthorizedText"));

    internal static CsStatement StageAnswered =>
        Cs.Return(McpToolEmit.New(EndpointEmit.GlobalType(TypeName), Statuses.Member("StageAnswered")));

    internal static CsStatement Denied(Operation.RefusalMask? mask) => mask is null
        ? Refusal(Statuses.Member("Forbidden"), Helpers.Member("ForbiddenText"))
        : Refusal(Statuses.Member("NotFound"), Cs.Literal(mask.Mask));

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
        var failed = McpToolEmit.Is(Cs.Id("__o").Member("Error"), McpToolEmit.Capture(Captured));
        var answers = mask is null ? new[] { kind } : new[] { Masked(bindings.OutcomeErrorKind, mask), kind };
        return Cs.If(failed, Cs.Body(answers));
    }

    private static CsStatement Masked(string kinds, Operation.RefusalMask mask)
    {
        var hidden = McpToolEmit.Is(Error.Member("Kind"), RefusalMasking.Hidden(EndpointEmit.Global(kinds)));
        if (mask.PublishedRefusals.Count > 0)
        {
            var published = McpToolEmit.AnyOf(mask.PublishedRefusals.Select(x => Cs.ConstantPattern(Cs.Literal(x))));
            hidden = Cs.Binary(CsOperator.AndAlso, hidden, McpToolEmit.IsNot(Error.Member("Message"), published));
        }

        return Cs.If(hidden, Cs.Body(Refusal(Statuses.Member("NotFound"), MaskedText(mask))));
    }

    private static CsExpression MaskedText(Operation.RefusalMask mask) => RefusalMasking.Text(
        Error.Member("Message"), Cs.Literal(mask.Mask), mask.EntryMask.Length == 0 ? [] : [mask.EntryMask]);

    private static CsExpression Helpers => EndpointEmit.Global("Neemle.ApiLite.ApiHelpers");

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
        Cs.Return(McpToolEmit.New(EndpointEmit.GlobalType(TypeName), status) with
        {
            Initializer = McpToolEmit.Initializer(Cs.Assign(Cs.Id(member), value)),
        });
}
