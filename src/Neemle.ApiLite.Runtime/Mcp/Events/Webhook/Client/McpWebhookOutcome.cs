namespace Neemle.ApiLite;

/// <summary>How an attempt to a webhook endpoint ended.</summary>
public enum McpWebhookOutcome
{
    /// <summary>The endpoint answered, with any status.</summary>
    Answered,

    /// <summary>No answer: the connection failed or the request was not sent.</summary>
    ConnectionRefused,

    /// <summary>No answer in time.</summary>
    Timeout,

    /// <summary>The TLS connection could not be made.</summary>
    TlsError,
}
