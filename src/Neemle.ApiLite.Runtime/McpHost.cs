using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

public abstract class McpHost
{
    // How a call that names no tool is answered: the JSON-RPC code and the text before the name. The legacy era answers
    // -32601 'Unknown MCP tool', the modern era -32602 'Unknown tool' (UC-041); the call routine is the same.
    internal readonly record struct UnknownTool(int Code, string Prefix)
    {
        internal string Answer(string id, string name) => McpWire.RpcError(id, Code, $"{Prefix}: {name}");
    }

    internal static readonly UnknownTool LegacyUnknownTool = new(-32601, "Unknown MCP tool");

    private static readonly IReadOnlyDictionary<string, string> NoSchemas = new Dictionary<string, string>(StringComparer.Ordinal);

    private static readonly IReadOnlyDictionary<string, McpGeneratedToolAccess> NoToolAccess =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, McpGeneratedToolAccess>(
            new Dictionary<string, McpGeneratedToolAccess>(StringComparer.Ordinal));

    private McpToolIndex? index;

    protected virtual IReadOnlyList<McpToolSpec> Catalogue => [];

    protected virtual IReadOnlyDictionary<string, string> OutputSchemas => NoSchemas;

    protected virtual IReadOnlyDictionary<string, McpGeneratedToolAccess> ToolAccess => NoToolAccess;

    protected virtual Task<string>? Dispatch(
        string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments) => null;

    // The overload the library calls: the same call, and the token that is cancelled when the request carrying it is
    // aborted. The default body is the six-parameter Dispatch, so a host that overrides only that one is called as it
    // always was. The generated override still targets the six-parameter one (the token reaches generated tools in
    // APIL-170).
    protected virtual Task<string>? Dispatch(
        string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments,
        CancellationToken cancellationToken) => Dispatch(name, services, caller, id, userId, arguments);

    // True for a tool that needs a caller who is a user: a call without one is refused 'Unauthorized' before the
    // arguments are read, so an anonymous caller learns nothing from an argument error. The generated host overrides
    // this from the tools' [Authorize] and [RequirePermission]; the tool's wrapper refuses an anonymous caller too.
    protected virtual bool RequiresAuthentication(string tool) => false;

    internal IReadOnlyList<McpToolSpec> BaseTools => Catalogue;

    internal IReadOnlyDictionary<string, McpGeneratedToolAccess> AccessRows => ToolAccess;

    // The request is the one JSON-RPC object the host framing parsed: text that is not valid is -32700, and a document
    // that is not an object (an array, a scalar, null, the default element) is -32600, for every method and before
    // routing, so none of them reaches a tool or answers a result.
    public async Task<string> AnswerAsync(
        string? method, JsonElement request, string id, McpCaller caller, IServiceProvider services,
        ApiLiteOptions options)
    {
        if (!JsonText.IsWellFormed(request)) return McpWire.RpcError(id, -32700, "Parse error");
        if (request.ValueKind != JsonValueKind.Object) return McpWire.RpcError(id, -32600, "Invalid Request");
        var listed = method == "tools/list" ? await ListAsync(caller, services, id) : "";
        return await McpJsonRpc.Route(
            method, id,
            () => McpJsonRpc.InitializeResult(options.McpServerName, options.Version, options.McpInstructions),
            () => listed,
            () => Call(request, id, caller, services, LegacyUnknownTool));
    }

    private async Task<string> ListAsync(McpCaller caller, IServiceProvider services, string id)
    {
        var catalogue = Catalogue;
        var hidden = await McpVisibleTools.HiddenAsync(catalogue, ToolAccess, caller, services, id);
        return McpOverlayView.Of(services, catalogue).ListJson(OutputSchemas, hidden);
    }

    // The one call routine of both eras: the era only chooses how an unknown tool is answered.
    internal async Task<string> Call(
        JsonElement request, string id, McpCaller caller, IServiceProvider services, UnknownTool unknown)
    {
        // The one reader of a tool call's params (the typed surface reads it too): an object with a string name.
        if (!new McpRequest(null, id, request).TryReadToolCall(out var call))
            return McpWire.RpcError(id, -32602, McpJsonRpc.ToolNameRequired);
        var (name, arguments) = call;
        var catalogue = Catalogue;
        var overlay = McpOverlayView.Of(services, catalogue);
        var declared = overlay.Index(services) ?? (index ??= new McpToolIndex(catalogue));
        if (!declared.Declared.ContainsKey(name)) return unknown.Answer(id, name);
        var runtime = overlay.Runtime(name);
        var userId = McpVisibility.UserOf(caller);
        if (Refusal(declared, name, arguments.Json, userId, id, runtime) is { } refusal) return refusal;
        var aborted = RequestAborted(services);
        if (runtime is not null)
            return await McpRuntimeCall.Run(
                runtime, new McpToolInvocation(name, services, caller, id, arguments.Json, aborted));
        return await (Dispatch(name, services, caller, id, userId, arguments.Json, aborted)
            ?? Task.FromResult(unknown.Answer(id, name)));
    }

    // The token of the request the call belongs to: its RequestAborted, as the HTTP context accessor holds it. A call
    // made outside a request (no services, no accessor, an accessor holding no context) has a token that is never
    // cancelled.
    private static CancellationToken RequestAborted(IServiceProvider? services) =>
        services?.GetService<IHttpContextAccessor>()?.HttpContext?.RequestAborted ?? CancellationToken.None;

    // What a call is refused with before it is dispatched, or null: no user for a tool that needs one, then the shape
    // and the values of the arguments.
    private string? Refusal(
        McpToolIndex declared, string name, JsonElement arguments, Guid userId, string id, McpRuntimeTool? runtime)
    {
        if (userId == Guid.Empty && (McpRegistryGate.NeedsUser(runtime) || RequiresAuthentication(name)))
            return McpGateAdapter.Unauthorized(id);
        return (declared.ValidateShape(name, arguments) ?? declared.ValidateValues(name, arguments)) is { } refused
            ? McpArgumentValidation.RefusedBeforeDispatch(id, refused)
            : null;
    }
}
