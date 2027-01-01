using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Xunit;
using static Neemle.ApiLite.Tests.OperationCallFixture;

namespace Neemle.ApiLite.Tests;

// APIL-237: what a run of the operation call does, next to what the REST endpoint of the same action does.
[Trait("Layer", "Unit")]
public sealed class OperationCallRunTests
{
    private const string User = "11111111-1111-1111-1111-111111111111";

    private const string Source = """
        #nullable enable
        using System;
        using System.Threading;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Tests;

        namespace Shop
        {
            public sealed record Order(int Number, string Name, DateTime At, decimal Total, Guid? Owner);

            [ApiController("orders")]
            public sealed class OrdersController
            {
                private static readonly Order Held = new(
                    7, "Żółć \"quoted\" <b>\n", new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), 10.50m, null);

                private readonly OperationScript script;

                public OrdersController(OperationScript script)
                {
                    this.script = script;
                    script.Log.Add("controller");
                }

                [Grpc] [Soap] [Get("one")]
                public Task<Outcome<Order>> One(CancellationToken ct)
                {
                    script.Token = ct;
                    return script.Answer(Held);
                }

                [Soap] [Authorize] [Get("mine")]
                public Task<Outcome<Order>> Mine() => script.Answer(Held);

                [Grpc] [Get("count")]
                public Task<Outcome<int>> Count(CancellationToken first, CancellationToken second)
                {
                    script.Token = first;
                    script.Second = second;
                    return script.Answer(42);
                }

                [Grpc] [Get("none")]
                public Task<Outcome<Order?>> Nothing() => script.Answer<Order?>(null);

                [Grpc] [Put("made")]
                public async Task<Outcome<string>> Made()
                {
                    var answered = await script.Answer("made");
                    return answered.Error is { } e ? Outcome<string>.Fail(e) : Outcome<string>.Created(answered.Value!);
                }
            }
        }
        """;

    private const string Catch =
        "catch (global::System.Exception __x) when (__x is global::Neemle.ApiLite.Tests.OperationUniqueViolation "
        + "&& ctx.Request.Method is not null)";

    private static readonly Lazy<Assembly> Configured = new(() => Load(
        Source, Properties("global::Neemle.ApiLite.Tests.OperationScript.Enter", Catch)));

    private static readonly Lazy<Assembly> SwitchedOff = new(() => Load(Source, Properties("none", "none")));

    private static readonly Lazy<Assembly> Unset = new(() => Load(Source));

    [Fact(DisplayName = "[APIL-237 AC2] the action gets the call token, not the request's abort token")]
    public async Task The_action_gets_the_call_token()
    {
        using var request = new CancellationTokenSource();
        using var call = new CancellationTokenSource();
        var script = new OperationScript();
        var context = Context(script, User);
        context.RequestAborted = request.Token;

        var result = await Call(Configured.Value, "OrdersController_One", context, call.Token);

        Assert.Equal(CallStatus.Ok, result.Status);
        Assert.Equal(call.Token, script.Token);
        Assert.NotEqual(context.RequestAborted, script.Token);
    }

    [Fact(DisplayName = "[APIL-237 AC2] an action that takes two tokens gets the call token in both")]
    public async Task Every_token_parameter_gets_the_call_token()
    {
        using var call = new CancellationTokenSource();
        var script = new OperationScript();

        await Call(Configured.Value, "OrdersController_Count", Context(script, User), call.Token);

        Assert.Equal(call.Token, script.Token);
        Assert.Equal(call.Token, script.Second);
    }

    [Theory(DisplayName = "[APIL-237 AC4] the value is the bytes REST sends for it, and a success carries no text")]
    [InlineData("OrdersController_One", "/api/v1/orders/one", 200)]
    [InlineData("OrdersController_Count", "/api/v1/orders/count", 200)]
    [InlineData("OrdersController_Nothing", "/api/v1/orders/none", 200)]
    [InlineData("OrdersController_Made", "/api/v1/orders/made", 201)]
    public async Task The_value_is_RESTs_bytes(string action, string route, int status)
    {
        var rest = await Rest(Configured.Value, route, Context(new OperationScript(), User));
        var result = await Call(Configured.Value, action, Context(new OperationScript(), User));

        Assert.Equal(status, rest.StatusCode);
        Assert.Equal(CallStatus.Ok, result.Status);
        Assert.Null(result.Text);
        Assert.Empty(result.Errors);
        Assert.NotEmpty(rest.Body);
        Assert.Equal(rest.Body, result.Value);
    }

    [Fact(DisplayName = "[APIL-237 AC3, AC7] the actor scope is entered before the controller is constructed and left "
        + "after the action")]
    public async Task The_actor_scope_surrounds_the_controller()
    {
        var script = new OperationScript();

        await Call(Configured.Value, "OrdersController_Mine", Context(script, User));

        Assert.Equal(["enter " + User, "controller", "action", "exit"], script.Log);
    }

    [Theory(DisplayName = "[APIL-237 AC3] an action that requires no authentication enters no actor scope")]
    [InlineData(User)]
    [InlineData(null)]
    public async Task An_anonymous_action_has_no_actor(string? user)
    {
        var script = new OperationScript();

        var result = await Call(Configured.Value, "OrdersController_One", Context(script, user));

        Assert.Equal(CallStatus.Ok, result.Status);
        Assert.Equal(["controller", "action"], script.Log);
    }

    [Theory(DisplayName = "[APIL-237 AC3] with the actor scope and the catch switched off or never set, neither is "
        + "in the call, and a subject that is no GUID is accepted as on REST")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Switched_off_means_absent(bool none)
    {
        var assembly = none ? SwitchedOff.Value : Unset.Value;
        var script = new OperationScript();

        var result = await Call(assembly, "OrdersController_Mine", Context(script, "not-a-guid"));

        Assert.Equal(CallStatus.Ok, result.Status);
        Assert.Equal(["controller", "action"], script.Log);
        var violating = new OperationScript { Thrown = new OperationUniqueViolation() };
        await Assert.ThrowsAsync<OperationUniqueViolation>(
            () => Call(assembly, "OrdersController_One", Context(violating, User)));
    }

    [Theory(DisplayName = "an action that requires authentication is not reached without a caller")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task No_caller_is_unauthenticated(bool actor)
    {
        var script = new OperationScript();

        var result = await Call(
            actor ? Configured.Value : Unset.Value, "OrdersController_Mine", Context(script, null));

        Assert.Equal(CallStatus.Unauthenticated, result.Status);
        Assert.Equal(ApiHelpers.UnauthorizedText, result.Text);
        Assert.Null(result.Value);
        Assert.Empty(script.Log);
    }

    [Fact(DisplayName = "[APIL-237 AC3] a subject the actor scope cannot take is the request error REST answers")]
    public async Task A_subject_that_is_no_guid_is_refused_as_on_REST()
    {
        var rest = await Rest(
            Configured.Value, "/api/v1/orders/mine", Context(new OperationScript(), "not-a-guid"));
        var script = new OperationScript();

        var result = await Call(Configured.Value, "OrdersController_Mine", Context(script, "not-a-guid"));

        Assert.Equal(400, rest.StatusCode);
        Assert.Equal(CallStatus.BadRequest, result.Status);
        Assert.Equal(Message(rest), result.Text);
        Assert.Empty(script.Log);
    }

    [Theory(DisplayName = "[APIL-237 AC3] a unique violation, of the action or thrown by it, answers Conflict with "
        + "REST's text")]
    [InlineData("OrdersController_One", "/api/v1/orders/one")]
    [InlineData("OrdersController_Mine", "/api/v1/orders/mine")]
    public async Task A_unique_violation_is_a_conflict(string action, string route)
    {
        static OperationScript Violating() => new() { Thrown = new OperationUniqueViolation() };
        var rest = await Rest(Configured.Value, route, Context(Violating(), User));
        var script = Violating();

        var result = await Call(Configured.Value, action, Context(script, User));

        Assert.Equal(409, rest.StatusCode);
        Assert.Equal(CallStatus.Conflict, result.Status);
        Assert.Equal(Message(rest), result.Text);
        Assert.Null(result.Value);
        Assert.Contains("action", script.Log);
    }

    [Fact(DisplayName = "[APIL-237 AC3] an exception the host's clause does not name passes to the protocol's guard")]
    public async Task Another_exception_is_not_caught()
    {
        var script = new OperationScript { Thrown = new InvalidOperationException("boom") };

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Call(Configured.Value, "OrdersController_One", Context(script, User)));
    }

    [Theory(DisplayName = "a failure of an unmasked action keeps its kind and message, as on REST")]
    [InlineData(OutcomeErrorKind.Validation, CallStatus.BadRequest)]
    [InlineData(OutcomeErrorKind.Forbidden, CallStatus.Forbidden)]
    [InlineData(OutcomeErrorKind.NotFound, CallStatus.NotFound)]
    [InlineData(OutcomeErrorKind.Conflict, CallStatus.Conflict)]
    public async Task A_failure_keeps_its_kind(OutcomeErrorKind kind, CallStatus status)
    {
        OperationScript Failing() => new() { Error = new OutcomeError(kind, "the \"message\"") };
        var rest = await Rest(Configured.Value, "/api/v1/orders/one", Context(Failing(), User));

        var result = await Call(Configured.Value, "OrdersController_One", Context(Failing(), User));

        Assert.Equal(ApiHelpers.StatusOf(kind), rest.StatusCode);
        Assert.Equal(status, result.Status);
        Assert.Equal("the \"message\"", result.Text);
        Assert.Equal(Message(rest), result.Text);
        Assert.Null(result.Value);
    }

    // The message of REST's error body.
    private static string? Message(EndpointRuntimeHarness.Captured rest)
    {
        using var body = JsonDocument.Parse(rest.Body);
        return body.RootElement.GetProperty("error").GetString();
    }
}
