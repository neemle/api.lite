namespace Neemle.ApiLite;

public sealed class McpOptions
{
    private static readonly TimeSpan LongestTimer = TimeSpan.FromMilliseconds(int.MaxValue);

    public int ZzUndocumentedMutant { get; set; }

    private McpEras eras = McpEras.Both;

    private TimeProvider timeProvider = TimeProvider.System;

    private TimeSpan keepAlive = TimeSpan.FromSeconds(15);

    private TimeSpan cacheTtl = TimeSpan.FromSeconds(60);

    private int maxStreams = 100;

    private int streamQueueFrames = 64;

    private TimeSpan progressMinInterval = TimeSpan.FromMilliseconds(100);

    private TimeSpan progressWriteTimeout = TimeSpan.FromSeconds(10);

    private McpEventDelivery eventDelivery = McpEventDelivery.Poll;

    private ReadOnlyMemory<byte> eventCursorKey;

    private int eventRingCapacity = 256;

    private int eventPayloadMaxBytes = 65536;

    private int eventMaxEventsBound = 1000;

    private int eventMaxAgeMsBound = 86400000;

    private int eventArgumentsMaxBytes = 8192;

    private int eventArgumentsMaxDepth = 16;

    private int eventNextPollMs = 30000;

    private int eventStreamReadMs = 1000;

    private int eventHeartbeatMs = 30000;

    private int eventHeartbeatMinMs = 1000;

    private int eventHeartbeatMaxMs = 60000;

    private int webhookTimeoutMs = 10000;

    private int webhookTtlMs = 3600000;

    private int webhookTtlMinMs = 60000;

    private int webhookTtlMaxMs = 86400000;

    private int webhookReadMs = 1000;

    private int webhookMaxAttempts = 5;

    private int webhookRetryBaseMs = 1000;

    public bool Events { get; set; }

    public McpEventDelivery EventDelivery
    {
        get => eventDelivery;
        set => eventDelivery = McpEventDeliveries.Valid(value)
            ? value
            : throw new ArgumentOutOfRangeException(
                nameof(value), value, "EventDelivery is a non-empty set of Poll, Push and Webhook");
    }

    /// <summary>
    /// The key of the cursors of the in-memory event source: empty (a random key per source) or at least 32 bytes.
    /// </summary>
    public ReadOnlyMemory<byte> EventCursorKey
    {
        get => eventCursorKey;
        set => eventCursorKey = value.Length is 0 or >= 32
            ? value.ToArray()
            : throw new ArgumentOutOfRangeException(
                nameof(value), value.Length, "EventCursorKey is empty or at least 32 bytes");
    }

    /// <summary>The occurrences the in-memory event source holds per event type.</summary>
    public int EventRingCapacity
    {
        get => eventRingCapacity;
        set => eventRingCapacity = OverZero(value, nameof(EventRingCapacity));
    }

    /// <summary>The most UTF-8 bytes of one event payload.</summary>
    public int EventPayloadMaxBytes
    {
        get => eventPayloadMaxBytes;
        set => eventPayloadMaxBytes = OverZero(value, nameof(EventPayloadMaxBytes));
    }

    /// <summary>The greatest maxEvents a read may ask for.</summary>
    public int EventMaxEventsBound
    {
        get => eventMaxEventsBound;
        set => eventMaxEventsBound = OverZero(value, nameof(EventMaxEventsBound));
    }

    /// <summary>The greatest maxAgeMs a read may ask for.</summary>
    public int EventMaxAgeMsBound
    {
        get => eventMaxAgeMsBound;
        set => eventMaxAgeMsBound = OverZero(value, nameof(EventMaxAgeMsBound));
    }

    /// <summary>The most UTF-8 bytes of subscription arguments.</summary>
    public int EventArgumentsMaxBytes
    {
        get => eventArgumentsMaxBytes;
        set => eventArgumentsMaxBytes = OverZero(value, nameof(EventArgumentsMaxBytes));
    }

    /// <summary>The deepest nesting of subscription arguments, the arguments object being level 1: 1 to 64.</summary>
    public int EventArgumentsMaxDepth
    {
        get => eventArgumentsMaxDepth;
        set => eventArgumentsMaxDepth = value is >= 1 and <= 64
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "EventArgumentsMaxDepth is 1 to 64");
    }

    public int EventNextPollMs
    {
        get => eventNextPollMs;
        set => eventNextPollMs = OverZero(value, nameof(EventNextPollMs));
    }

    public int EventStreamReadMs
    {
        get => eventStreamReadMs;
        set => eventStreamReadMs = OverZero(value, nameof(EventStreamReadMs));
    }

    public int EventHeartbeatMs
    {
        get => eventHeartbeatMs;
        set => eventHeartbeatMs = OverZero(value, nameof(EventHeartbeatMs));
    }

    public int EventHeartbeatMinMs
    {
        get => eventHeartbeatMinMs;
        set => eventHeartbeatMinMs = OverZero(value, nameof(EventHeartbeatMinMs));
    }

    public int EventHeartbeatMaxMs
    {
        get => eventHeartbeatMaxMs;
        set => eventHeartbeatMaxMs = OverZero(value, nameof(EventHeartbeatMaxMs));
    }

    /// <summary>The milliseconds one attempt of the default webhook client may take.</summary>
    public int WebhookTimeoutMs
    {
        get => webhookTimeoutMs;
        set => webhookTimeoutMs = OverZero(value, nameof(WebhookTimeoutMs));
    }

    /// <summary>The milliseconds a webhook subscription is granted when it asks for none.</summary>
    public int WebhookTtlMs
    {
        get => webhookTtlMs;
        set => webhookTtlMs = OverZero(value, nameof(WebhookTtlMs));
    }

    /// <summary>The fewest milliseconds a webhook subscription is granted.</summary>
    public int WebhookTtlMinMs
    {
        get => webhookTtlMinMs;
        set => webhookTtlMinMs = OverZero(value, nameof(WebhookTtlMinMs));
    }

    /// <summary>The most milliseconds a webhook subscription that expires is granted.</summary>
    public int WebhookTtlMaxMs
    {
        get => webhookTtlMaxMs;
        set => webhookTtlMaxMs = OverZero(value, nameof(WebhookTtlMaxMs));
    }

    /// <summary>The milliseconds between two looks for occurrences to deliver to webhooks.</summary>
    public int WebhookReadMs
    {
        get => webhookReadMs;
        set => webhookReadMs = OverZero(value, nameof(WebhookReadMs));
    }

    /// <summary>The most attempts of one webhook message.</summary>
    public int WebhookMaxAttempts
    {
        get => webhookMaxAttempts;
        set => webhookMaxAttempts = OverZero(value, nameof(WebhookMaxAttempts));
    }

    /// <summary>The milliseconds before the second attempt of a webhook message; each later wait doubles.</summary>
    public int WebhookRetryBaseMs
    {
        get => webhookRetryBaseMs;
        set => webhookRetryBaseMs = OverZero(value, nameof(WebhookRetryBaseMs));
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

    private static int OverZero(int value, string option) => value > 0
        ? value
        : throw new ArgumentOutOfRangeException(nameof(value), value, $"{option} is over zero");
}
