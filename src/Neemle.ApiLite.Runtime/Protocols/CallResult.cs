namespace Neemle.ApiLite;

// How an operation call ended. Each protocol has its own table from these to its wire.
public enum CallStatus
{
    // The action succeeded, whether or not it created something.
    Ok,
    Unauthenticated,
    Forbidden,
    BadRequest,
    NotFound,
    Conflict,

    // An admission stage refused and wrote its own HTTP answer, which stands.
    StageAnswered,

    // Something unexpected failed; the text is constant.
    Internal,
}

// What the operation call hands back to a protocol: texts and bytes only, no application type.
public sealed class CallResult(CallStatus status)
{
    public CallStatus Status { get; } = status;

    // The text REST would answer a refusal with; null where there is none.
    public string? Text { get; init; }

    // The broken rules of a request in list mode; empty otherwise. Truncated says that at least one was left out.
    public IReadOnlyList<ValidationError> Errors { get; init; } = [];

    public bool Truncated { get; init; }

    // The result as UTF-8 JSON, written by REST's codec; null where the action gave none.
    public byte[]? Value { get; init; }
}
