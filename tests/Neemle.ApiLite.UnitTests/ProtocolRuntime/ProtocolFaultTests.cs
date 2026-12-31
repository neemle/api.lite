using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProtocolFaultTests : IDisposable
{
    private const string Secret = "connection string of the application";

    private readonly PatLogCapture logs = new();
    private readonly ServiceProvider services;

    public ProtocolFaultTests() =>
        services = new ServiceCollection().AddLogging(b => b.AddProvider(logs)).BuildServiceProvider();

    public void Dispose() => services.Dispose();

    [Fact(DisplayName = "[APIL-235 AC4] a result of a call that did not fail passes through, and nothing is logged")]
    public async Task A_result_passes_through()
    {
        var answered = new CallResult(CallStatus.NotFound) { Text = "no such row" };

        var result = await ProtocolFault.GuardAsync(Context(), () => Task.FromResult(answered));

        Assert.Same(answered, result);
        Assert.DoesNotContain("A protocol call failed", logs.All);
    }

    [Fact(DisplayName = "[APIL-235 AC4] an unexpected exception is logged and answered with a constant text")]
    public async Task An_unexpected_exception_is_answered_with_a_constant()
    {
        var result = await ProtocolFault.GuardAsync(Context(), ThrowLater);

        AssertConstant(result);
        Assert.Contains("Neemle.ApiLite.Protocols A protocol call failed", logs.All);
        Assert.Contains(Secret, logs.All);
    }

    [Fact(DisplayName = "[APIL-235 AC4] a call that throws before it returns a task is answered the same way")]
    public async Task A_synchronous_throw_is_answered_with_a_constant()
    {
        var result = await ProtocolFault.GuardAsync(Context(), () => throw new InvalidOperationException(Secret));

        AssertConstant(result);
        Assert.Contains(Secret, logs.All);
    }

    [Fact(DisplayName = "[APIL-235 AC4] a cancellation after the call's token fired is expected and not logged")]
    public async Task A_cancellation_of_the_call_is_not_logged()
    {
        var context = Context();
        context.RequestAborted = new CancellationToken(canceled: true);

        var result = await ProtocolFault.GuardAsync(
            context, () => Task.FromCanceled<CallResult>(context.RequestAborted));

        AssertConstant(result);
        Assert.DoesNotContain("A protocol call failed", logs.All);
    }

    [Fact(DisplayName = "[APIL-235 AC4] a cancellation that is not the call's is unexpected: logged")]
    public async Task A_cancellation_of_something_else_is_logged()
    {
        var result = await ProtocolFault.GuardAsync(
            Context(), () => Task.FromException<CallResult>(new OperationCanceledException(Secret)));

        AssertConstant(result);
        Assert.Contains(Secret, logs.All);
    }

    private DefaultHttpContext Context() => new() { RequestServices = services };

    private static async Task<CallResult> ThrowLater()
    {
        await Task.Yield();
        throw new InvalidOperationException(Secret);
    }

    private static void AssertConstant(CallResult result)
    {
        Assert.Equal(CallStatus.Internal, result.Status);
        Assert.Equal("Internal error", result.Text);
        Assert.Empty(result.Errors);
        Assert.False(result.Truncated);
        Assert.Null(result.Value);
    }
}
