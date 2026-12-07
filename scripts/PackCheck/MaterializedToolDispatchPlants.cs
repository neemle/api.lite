using F = PackCheck.MaterializedToolCheck;
using static PackCheck.MaterializedToolPlants;

namespace PackCheck;

// The dispatch of the self-test of MaterializedToolCheck (APIL-60): the text of the member that holds the switch and of
// its one arm, and the planted samples of them (the arm, its end, the arms before it, the member header of the switch).
// The samples are built by MaterializedToolPlants.Sample, which writes the rest of the text.
internal static class MaterializedToolDispatchPlants
{
    internal const string Dispatch =
        "private static global::System.Collections.Generic.IReadOnlyDictionary<string, string>\n"
        + "    GeneratedOutputSchemas() => new global::System.Collections.Generic.Dictionary<string, string>(\n"
        + "    global::System.StringComparer.Ordinal)"
        + " { };\n\nprivate global::System.Threading.Tasks.Task<string>? GeneratedTool(\n    string __name,\n"
        + "    global::System.IServiceProvider __sp,\n    global::Neemle.ApiLite.McpCaller __pat,\n    string __id,\n"
        + "    global::System.Guid __uid,\n    global::System.Text.Json.JsonElement __a) => __name switch\n{\n";

    internal const string Arm = "    \"materialized.pick\" => MaterializedPickTool(__sp, __pat, __id, __uid, __a),\n";

    internal const string DispatchEnd = "    _ => null\n};\n";

    // The dispatch: exactly one arm, token for token, in the same switch of the same type.
    internal static Case[] Planted() => [.. TheArm(), .. TheSwitch()];

    private static Case[] TheArm() =>
    [
        new("no dispatch arm", Sample(new() { Arms = "" }), F.NoDispatch),
        new("the arm calls another method",
            Sample(new() { Arms = Arm.Replace("MaterializedPickTool", "Other") }), F.NoDispatch),
        new("two arms call the wrapper",
            Sample(new() { Arms = Arm + Arm.Replace("materialized.pick", "again") }), F.NoDispatch),
        new("the arm names another tool", Sample(new() { Arms = Arm.Replace("materialized.pick", "other.tool") }),
            F.DispatchMismatch, "expected `\"materialized.pick\"`, found `\"other.tool\"`"),
        new("the arm passes other arguments", Sample(new() { Arms = Arm.Replace("__uid, __a", "__uid, null") }),
            F.DispatchMismatch, "expected `__a`, found `null`"),
    ];

    // The switch: its selector, the method it is in, the member before it, and the arms before and after the arm.
    private static Case[] TheSwitch() =>
    [
        new("a switch on another parameter than the tool's name",
            Sample(new() { Switch = Dispatch.Replace("=> __name switch", "=> __id switch") }), F.DispatchMismatch,
            "the switch: at token"),
        new("the switch in a method of another name",
            Sample(new() { Switch = Dispatch.Replace("GeneratedTool(", "UnusedTool(") }), F.DispatchMismatch,
            "expected `GeneratedTool`, found `UnusedTool`"),
        new("the switch in a member after a token that is no boundary",
            Sample(new() { Switch = Dispatch.Replace("{ };\n\nprivate", "{ } int x private") }), F.DispatchMismatch,
            "does not stand after"),
        new("a guarded arm before the arm",
            Sample(new() { Arms = "    var _ when __name == \"materialized.pick\" => null,\n" + Arm }),
            F.DispatchMismatch, "an arm before it starts `var`"),
        new("a comma before the arm", Sample(new() { Arms = ",\n" + Arm }), F.DispatchMismatch,
            "an arm before it starts nothing"),
        new("an arm of the same tool before the arm",
            Sample(new() { Arms = Arm.Replace("MaterializedPickTool", "Other") + Arm }), F.DispatchMismatch,
            "an arm before it starts `\"materialized.pick\"`"),
        new("a call chained on the arm",
            Sample(new() { Arms = Arm.Replace("__a),", "__a).ContinueWith(_ => \"x\"),") }), F.DispatchMismatch,
            "the arm is followed by `.`, not by `,` or `}`"),
        new("an arm that does not follow a comma",
            Sample(new() { Arms = "    \"z\" => 1\n" + Arm }), F.DispatchMismatch, "the arm stands after `1`"),
    ];
}
