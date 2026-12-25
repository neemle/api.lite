using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

// The declared event types as the values the generated host hands the runtime. A part the build could not read is
// written as null, which the registry refuses at start-up: nothing is left out and nothing is put in its place.
internal static class McpEventEmit
{
    private const string Runtime = "global::Neemle.ApiLite.";

    internal static CsType ListType { get; } = Cs.Generic(
        "global::System.Collections.Generic.IReadOnlyList", Cs.Type(Runtime + "McpEventType"));

    internal static CsExpression Array(IReadOnlyList<McpEventDeclarations.Declared> events) =>
        McpToolEmit.ArrayOf(Cs.Type(Runtime + "McpEventType"), events.Select(Value).ToArray());

    private static CsExpression Value(McpEventDeclarations.Declared declared) =>
        McpToolEmit.New(
            Cs.Type(Runtime + "McpEventType"),
            Text(declared.Name), Text(declared.Description), Delivery(declared.Delivery),
            Text(declared.InputSchema), Text(declared.PayloadSchema), Security(declared.Access));

    private static CsExpression Text(string? value) => value is null
        ? new CsExpression(ExpressionKind.NullForgiving, "", new Values<CsExpression>(new[] { Cs.Literal(null) }))
        : Cs.Literal(value);

    private static CsExpression Delivery(int modes) =>
        new CsExpression(
            ExpressionKind.Cast, "",
            new Values<CsExpression>(new[] { CsEmit.Parenthesized(Cs.Literal(modes)) }))
        {
            Type = Cs.Type(Runtime + "McpEventDelivery"),
        };

    private static CsExpression Security(McpEventDeclarations.Access? access)
    {
        var factory = CsEmit.TypeReference(Runtime + "McpToolAccess");
        // MUTANT AC3: a missing access is treated as Public.
        var required = access is null ? factory.Member("Public")
            : access.Permission is { } permission ? factory.Member("Permission").Call(Cs.Literal(permission))
            : factory.Member("Authenticated");
        return McpToolEmit.New(Cs.Type(Runtime + "McpToolSecurity"), required);
    }
}
