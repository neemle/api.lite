namespace Neemle.ApiLite;

public sealed class McpOptions
{
    private static readonly TimeSpan LongestTimer = TimeSpan.FromMilliseconds(int.MaxValue);

    private McpEras eras = McpEras.Both;

    private TimeProvider timeProvider = TimeProvider.System;

    private TimeSpan keepAlive = TimeSpan.FromSeconds(15);

    private TimeSpan cacheTtl = TimeSpan.FromSeconds(60);

    private int maxStreams = 100;

    private int streamQueueFrames = 64;

    private TimeSpan progressMinInterval = TimeSpan.FromMilliseconds(100);

    private TimeSpan progressWriteTimeout = TimeSpan.FromSeconds(10);

    private McpEventDelivery eventDelivery = McpEventDelivery.Poll;

    public bool Events { get; set; }

    public McpEventDelivery EventDelivery
    {
        get => eventDelivery;
        set => eventDelivery = McpEventDeliveries.Valid(value)
            ? value
            : throw new ArgumentOutOfRangeException(
                nameof(value), value, "EventDelivery is a non-empty set of Poll, Push and Webhook");
    }

    public TimeSpan CacheTtl
    {
        get => cacheTtl;
        set => cacheTtl = value >= TimeSpan.Zero
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "CacheTtl is not negative");
    }

    // The origins, besides the server's own, that a browser may call the MCP endpoint from, written as scheme://host[:port]
    // (an absent port is the default of the scheme; the scheme and the host are compared without regard to case) or as
    // the literal null. A request that carries no Origin header, or one equal to the request's own origin, needs no entry.
    public IList<string> AllowedOrigins { get; } = [];

    public McpEras Eras
    {
        get => eras;
        set => eras = Enum.IsDefined(value)
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "Eras is Legacy, Modern or Both");
    }

    public TimeProvider TimeProvider
    {
        get => timeProvider;
        set => timeProvider = value ?? throw new ArgumentNullException(nameof(value));
    }

    public TimeSpan KeepAlive
    {
        get => keepAlive;
        set => keepAlive = value > TimeSpan.Zero && value <= LongestTimer
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "KeepAlive is over zero and fits a timer");
    }

    public int MaxStreams
    {
        get => maxStreams;
        set => maxStreams = value > 0
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "MaxStreams is over zero");
    }

    public int StreamQueueFrames
    {
        get => streamQueueFrames;
        set => streamQueueFrames = value > 0
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "StreamQueueFrames is over zero");
    }

    public TimeSpan ProgressMinInterval
    {
        get => progressMinInterval;
        set => progressMinInterval = value >= TimeSpan.Zero
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "ProgressMinInterval is not negative");
    }

    public TimeSpan ProgressWriteTimeout
    {
        get => progressWriteTimeout;
        set => progressWriteTimeout = value > TimeSpan.Zero && value <= LongestTimer
            ? value
            : throw new ArgumentOutOfRangeException(
                nameof(value), value, "ProgressWriteTimeout is over zero and fits a timer");
    }
}
