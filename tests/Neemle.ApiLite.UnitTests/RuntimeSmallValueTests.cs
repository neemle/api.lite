using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 P1 (Runtime, unit stage): the small value types and helpers of the runtime, called directly.
[Trait("Layer", "Unit")]
public sealed class RuntimeSmallValueTests
{
    [Fact(DisplayName = "a receipt exists only for a keyed write and carries its version, discriminator and ids")]
    public void A_receipt_exists_for_a_keyed_write()
    {
        var id = Guid.NewGuid();

        var keyed = McpIdempotentReceipt.For(true, "thing", id, true);

        Assert.Null(McpIdempotentReceipt.For(false, "thing", id, false));
        Assert.Equal(new McpIdempotentReceipt(1, "idempotent_write", "thing", id, true), keyed);
        Assert.Equal(1, keyed!.SchemaVersion);
    }

    [Fact(DisplayName = "McpArguments names its members, tells present from absent, and reads a string")]
    public void McpArguments_reads_its_json()
    {
        using var document = JsonDocument.Parse("{\"a\":\"x\",\"b\":3}");
        var arguments = new McpArguments(document.RootElement);
        var none = new McpArguments(default);

        Assert.Equal(["a", "b"], arguments.Names.Order().ToArray());
        Assert.True(arguments.Has("a"));
        Assert.False(arguments.Has("c"));
        Assert.False(none.Has("a"));
        Assert.Equal("x", arguments.String("a"));
        Assert.Null(arguments.String("c"));
        Assert.Equal(JsonValueKind.Object, arguments.Json.ValueKind);
        Assert.Empty(none.Names);
    }

    [Fact(DisplayName = "a tool call reads only a request whose params name a string tool, with its arguments or none")]
    public void A_tool_call_is_read_from_params()
    {
        static McpRequest Request(string json) => new("tools/call", "1", JsonDocument.Parse(json).RootElement);

        Assert.True(Request("{\"params\":{\"name\":\"t\",\"arguments\":{\"k\":1}}}").TryReadToolCall(out var withArgs));
        Assert.True(Request("{\"params\":{\"name\":\"t\"}}").TryReadToolCall(out var bare));
        Assert.False(Request("{}").TryReadToolCall(out _));
        Assert.False(Request("{\"params\":3}").TryReadToolCall(out _));
        Assert.False(Request("{\"params\":{\"arguments\":{}}}").TryReadToolCall(out _));
        Assert.False(Request("{\"params\":{\"name\":4}}").TryReadToolCall(out _));
        Assert.Equal("t", withArgs.Name);
        Assert.True(withArgs.Arguments.Has("k"));
        Assert.Equal("t", bare.Name);
        Assert.False(bare.Arguments.Has("k"));
        var request = new McpRequest(null, "7", default);
        Assert.Null(request.Method);
        Assert.Equal("7", request.Id);
    }

    [Fact(DisplayName = "request facts are created once per request and replaced when the slot holds something else")]
    public void Request_facts_are_one_per_request()
    {
        var ctx = new DefaultHttpContext();

        var first = RequestFacts.Of(ctx);
        first.TenantId = Guid.NewGuid();
        first.ScopeId = Guid.NewGuid();

        Assert.Same(first, RequestFacts.Of(ctx));
        Assert.Same(first, RequestFacts.Of(ctx));
        ctx.Items[ctx.Items.Keys.Single()] = "not facts";
        var replaced = RequestFacts.Of(ctx);
        Assert.NotSame(first, replaced);
        Assert.Null(replaced.TenantId);
        Assert.Null(replaced.ScopeId);
    }

    [Fact(DisplayName = "Optional tells absent from present, and present null from a value")]
    public void Optional_tells_absent_from_present()
    {
        Assert.False(Optional<string>.Absent.IsPresent);
        Assert.True(Optional<string>.Of(null).IsPresent);
        Assert.Null(Optional<string>.Of(null).Value);
        Assert.Equal("v", Optional<string>.Of("v").Value);
        Assert.NotEqual(Optional<string>.Absent, Optional<string>.Of(null));
    }

    [Fact(DisplayName = "StrictNumeric and Clearable keep unchanged, cleared and set apart")]
    public void Strict_numeric_and_clearable_keep_three_states()
    {
        Assert.True(StrictNumeric<int>.Unchanged.IsUnchanged);
        Assert.True(StrictNumeric<int>.Cleared.IsCleared);
        Assert.True(StrictNumeric<int>.Of(4).IsSet);
        Assert.Equal(4, StrictNumeric<int>.Of(4).Value);
        Assert.False(StrictNumeric<int>.Of(4).IsCleared);
        Assert.False(StrictNumeric<int>.Cleared.IsSet);
        Assert.False(StrictNumeric<int>.Unchanged.IsSet);
        Assert.Null(StrictNumeric<int>.Cleared.Value);
        Assert.Equal(ClearableState.Set, StrictNumeric<int>.Of(1).State);
        Assert.True(Clearable<Guid>.Unchanged.IsUnchanged);
        Assert.True(Clearable<Guid>.Cleared.IsCleared);
        Assert.True(Clearable<Guid>.Of(Guid.Empty).IsSet);
        Assert.Equal(ClearableState.Cleared, Clearable<Guid>.Cleared.State);
        Assert.False(Clearable<Guid>.Of(Guid.Empty).IsUnchanged);
    }

    [Fact(DisplayName = "a permission denial record keeps what it was given")]
    public void A_permission_denial_keeps_its_fields()
    {
        var actor = Guid.NewGuid();
        var tenant = Guid.NewGuid();
        var entity = Guid.NewGuid();

        var audit = new PermissionDenialAudit(actor, tenant, null, "thing", entity, "update");

        Assert.Equal((actor, tenant, (Guid?)null, "thing", entity, "update"),
            (audit.ActorUserId, audit.TenantId, audit.ScopeId, audit.EntityType, audit.EntityId, audit.Attempted));
        Assert.Equal(audit with { ScopeId = null }, audit);
    }

    [Fact(DisplayName = "the options keep their defaults and take new values, instructions included")]
    public void The_options_have_defaults()
    {
        var options = new ApiLiteOptions();

        Assert.Equal(("API", "1.0.0", "/openapi.json", "/mcp", "api"),
            (options.Title, options.Version, options.OpenApiPath, options.McpPath, options.McpServerName));
        Assert.Null(options.McpInstructions);
        options.McpInstructions = "read me";
        Assert.Equal("read me", options.McpInstructions);
    }

    [Fact(DisplayName = "the JSON-RPC id is read raw from an object, scalar only when asked, and recovered from bytes")]
    public void The_rpc_id_is_read_raw()
    {
        static JsonElement Root(string json) => JsonDocument.Parse(json).RootElement;

        Assert.Equal("1", McpRpcId.Read(Root("{\"id\":1}"), true));
        Assert.Equal("\"a\"", McpRpcId.Read(Root("{\"id\":\"a\"}"), true));
        Assert.Null(McpRpcId.Read(Root("{\"id\":{\"x\":1}}"), true));
        Assert.Equal("{\"x\":1}", McpRpcId.Read(Root("{\"id\":{\"x\":1}}"), false));
        Assert.Null(McpRpcId.Read(Root("{}"), false));
        Assert.Null(McpRpcId.Read(Root("[1]"), false));
        Assert.Equal("5", McpRpcId.Recover("{\"id\":5}"u8.ToArray(), true));
        Assert.Null(McpRpcId.Recover("{\"id\":"u8.ToArray(), true));
        Assert.Null(McpRpcId.Recover("{\"id\":[1]}"u8.ToArray(), true));
    }

    [Fact(DisplayName = "a prose token is quoted with JSON escapes and a null token is refused")]
    public void A_prose_token_is_quoted()
    {
        Assert.Equal("\"a\\\"b\\\\c\"", McpProse.Quoted("a\"b\\c"));
        Assert.Equal("\"é<\"", McpProse.Quoted("é<"));
        Assert.Throws<ArgumentNullException>(() => McpProse.Quoted(null!));
    }

    [Fact(DisplayName = "a fragment value hands back what it was given")]
    public void A_fragment_value_hands_back_its_value()
    {
        Assert.Equal("f", McpFragmentValue.Of("f").Get());
        Assert.Equal(3, new McpFragmentValue<int>(3).Get());
    }
}
