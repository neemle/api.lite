using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-126 AC 5: the sink of list mode holds at most Cap errors and says when it dropped one.
[Trait("Layer", "Unit")]
public sealed class ValidationErrorSinkTests
{
    private static ValidationErrorSink Filled(int count)
    {
        var sink = new ValidationErrorSink();
        for (var i = 0; i < count; i++) sink.Add("f", "c", "m");
        return sink;
    }

    [Fact(DisplayName = "[SEC][UC-027] a new sink is empty and not truncated")]
    public void A_new_sink_is_empty()
    {
        var sink = new ValidationErrorSink();

        Assert.Equal((0, false), (sink.Count, sink.Truncated));
        Assert.Empty(sink.Errors);
    }

    [Theory(DisplayName = "[SEC][UC-027] the hundredth error is stored, and only a dropped one truncates")]
    [InlineData(1, 1, false)]
    [InlineData(99, 99, false)]
    [InlineData(100, 100, false)]
    [InlineData(101, 100, true)]
    [InlineData(150, 100, true)]
    public void The_cap_bounds_the_errors(int added, int stored, bool truncated)
    {
        var sink = Filled(added);

        Assert.Equal((stored, truncated), (sink.Count, sink.Truncated));
        Assert.Equal(stored, sink.Errors.Count);
        Assert.Equal(100, ValidationErrorSink.Cap);
    }

    [Fact(DisplayName = "[UC-027] errors are kept in the order they were added, identical ones included")]
    public void Errors_are_kept_as_added()
    {
        var sink = new ValidationErrorSink();
        sink.Add("a", "one", "first");
        sink.Add("b", "two", "second");
        sink.Add("a", "one", "first");

        Assert.Equal(
            new[]
            {
                new ValidationError("a", "one", "first"), new ValidationError("b", "two", "second"),
                new ValidationError("a", "one", "first"),
            },
            sink.Errors.ToArray());
    }
}
