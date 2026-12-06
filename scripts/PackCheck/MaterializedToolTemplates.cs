namespace PackCheck;

// The exact shape of the text the generators write for the tool of the materialized peer consumer (APIL-60): the
// wrapper of materialized.pick, its catalogue entry and the type that holds them. `§name` is a placeholder (see
// ExactTemplate): the numbered locals, the plain strings of the refusals and the name of the type are free; everything
// else, the order of the statements, the one call of Pick on a new instance of the controller, the argument order of
// the shape's constructor and the read of the argument "added" into the local that the constructor takes, is fixed.
// A change of the generated shape that is meant is a change of this template, made on purpose.
internal static class MaterializedToolTemplates
{
    internal const string WrapperName = "MaterializedPickTool";

    internal static readonly ExactTemplate Wrapper = new("""
        private async global::System.Threading.Tasks.Task<string> MaterializedPickTool(
            global::System.IServiceProvider __sp,
            global::Neemle.ApiLite.McpCaller __pat,
            string __id,
            global::System.Guid __uid,
            global::System.Text.Json.JsonElement __a)
        {
            var §k0 = global::Neemle.ApiLite.McpArgs.Str(__a, §s_key);
            if (§k0 is not { } §b0)
            {
                return global::Neemle.ApiLite.McpWire.ToolError(__id, §s_refusal0);
            }
            var §k1 = global::Neemle.ApiLite.McpArgs.Str(__a, "added");
            if (await AdmitTenancy(
                __sp, __id, __uid, global::Neemle.ApiLite.McpTenancyClass.TenantFree, null, null, null, null)
                is { } §admission)
            {
                return §admission;
            }
            var __outcome = await new global::PackConsumer.Materialized.MaterializedTools().Pick(
                new global::PackConsumer.Materialized.MaterializedToolShape(§b0, §k1));
            if (__outcome.Error is { } __e)
            {
                return __e.Kind is global::Neemle.ApiLite.OutcomeErrorKind.NotFound
                    or global::Neemle.ApiLite.OutcomeErrorKind.Forbidden
                    ? global::Neemle.ApiLite.McpWire.ToolError(__id, §s_refusal1)
                    : global::Neemle.ApiLite.McpWire.ToolError(
                        __id,
                        __e.Message,
                        global::Neemle.ApiLite.McpWire.BuildToolErrorEnvelope(__e.Kind, __e.Message));
            }
            if (__outcome.Value is not { } __v)
            {
                return global::Neemle.ApiLite.McpWire.ToolError(__id, §s_refusal2);
            }
            return global::Neemle.ApiLite.McpWire.ToolText(
                __id, global::PackConsumer.Materialized.DoneView.Render(__v));
        }
        """);

    // The entry of the tool in the catalogue, with the argument "added" exactly once, in the form the generators write.
    internal static readonly ExactTemplate Entry = new("""
        new(
            "materialized.pick",
            §s_description,
            new global::Neemle.ApiLite.McpToolArgumentSpec[]
            {
                new("name", "string", true, null, false, null),
                new("added", "string", false, null, false, null)
            })
        """);

    // The header of the type that holds the wrapper and the catalogue: the four tokens before its opening brace.
    internal static readonly ExactTemplate Type = new("public partial class §T");
}
