// Provenance: APIL-235, FULL, round 3. The source below this line is the reviewer's, unchanged.
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class DeadlineShutdownReviewTests
{
    [Fact]
    public void A_callback_failure_cannot_escape_after_the_logger_factory_is_disposed()
    {
        var time = new ManualTimeProvider();
        var deadline = TimeSpan.FromSeconds(5);
        using var services = new ServiceCollection()
            .AddLogging()
            .BuildServiceProvider();

        var context = new DefaultHttpContext { RequestServices = services };
        using var call = new CallToken(context, deadline, time);

        var callbacks = 0;
        call.Token.Register(() => callbacks++);
        call.Token.Register(() =>
            throw new InvalidOperationException("Application cleanup failed"));

        services.Dispose();

        var escaped = Record.Exception(() => time.Advance(deadline));

        Assert.Null(escaped);
        Assert.True(call.DeadlinePassed);
        Assert.True(call.Token.IsCancellationRequested);
        Assert.Equal(1, callbacks);
    }
}
