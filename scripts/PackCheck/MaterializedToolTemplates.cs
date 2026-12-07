namespace PackCheck;

// The exact shape of the text the generators write for the tool of the materialized peer consumer (APIL-60): the
// wrapper of materialized.pick, its catalogue entry and the type that holds them. `§name` is a placeholder (see
// ExactTemplate): the numbered locals (of the generated shape, all different), the description of the tool and the
// name of the type are free; everything else, the keys of the two reads, the messages, the order of the statements,
// the admission stage block (APIL-27: resolved from the provider, asked once with the request's context, its refusal
// returned as McpAnswer(__http, __id), after the tenancy admission and before the call), the one call of Pick on a new
// instance of the controller, the argument order of the shape's constructor and the read of the argument "added" into
// the local that the constructor takes, is fixed.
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
            var §l_k0 = global::Neemle.ApiLite.McpArgs.Str(__a, "name");
            if (§l_k0 is not { } §l_b0)
            {
                return global::Neemle.ApiLite.McpWire.ToolError(__id, "Nothing to pick");
            }
            var §l_k1 = global::Neemle.ApiLite.McpArgs.Str(__a, "added");
            if (await AdmitTenancy(
                __sp, __id, __uid, global::Neemle.ApiLite.McpTenancyClass.TenantFree, null, null, null, null)
                is { } §l_admission)
            {
                return §l_admission;
            }
            var __stage = global::Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
                .GetService<global::Neemle.ApiLite.IAdmissionStage>(__sp);
            if (__stage is not null)
            {
                var __http = global::Neemle.ApiLite.AdmissionRefusal.ContextOf(__sp);
                if (!await __stage.AdmitAsync(__http))
                {
                    return global::Neemle.ApiLite.AdmissionRefusal.McpAnswer(__http, __id);
                }
            }
            var __outcome = await new global::PackConsumer.Materialized.MaterializedTools().Pick(
                new global::PackConsumer.Materialized.MaterializedToolShape(§l_b0, §l_k1));
            if (__outcome.Error is { } __e)
            {
                return __e.Kind is global::Neemle.ApiLite.OutcomeErrorKind.NotFound
                    or global::Neemle.ApiLite.OutcomeErrorKind.Forbidden
                    ? global::Neemle.ApiLite.McpWire.ToolError(__id, "Nothing to pick")
                    : global::Neemle.ApiLite.McpWire.ToolError(
                        __id,
                        __e.Message,
                        global::Neemle.ApiLite.McpWire.BuildToolErrorEnvelope(__e.Kind, __e.Message));
            }
            if (__outcome.Value is not { } __v)
            {
                return global::Neemle.ApiLite.McpWire.ToolError(__id, "Nothing to pick");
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

    // The header of the type that holds the wrapper, the catalogue and the dispatch: the four tokens before its brace.
    internal static readonly ExactTemplate Type = new("public partial class §t_T");

    // The one arm of the generated dispatch that calls the wrapper.
    internal static readonly ExactTemplate Arm =
        new("\"materialized.pick\" => MaterializedPickTool(__sp, __pat, __id, __uid, __a)");

    // The header of the member that holds the dispatch, up to the switch keyword before its brace: the method the
    // generators name GeneratedTool, its parameters, and the switch on the tool's name (`__name`, not another
    // parameter of the method).
    internal static readonly ExactTemplate DispatchHead = new("""
        private global::System.Threading.Tasks.Task<string>? GeneratedTool(
            string __name,
            global::System.IServiceProvider __sp,
            global::Neemle.ApiLite.McpCaller __pat,
            string __id,
            global::System.Guid __uid,
            global::System.Text.Json.JsonElement __a) => __name switch
        """);

    // The head of the catalogue member, up to the opening brace of its array.
    internal static readonly ExactTemplate CatalogueHead = new("""
        private static global::System.Collections.Generic.IReadOnlyList<global::Neemle.ApiLite.McpToolSpec>
            GeneratedCatalogue() => new global::Neemle.ApiLite.McpToolSpec[] {
        """);

    internal const string CatalogueName = "GeneratedCatalogue";

    // The name of the tool as the arm and the catalogue entry write it.
    internal const string ToolLiteral = "\"materialized.pick\"";
}
