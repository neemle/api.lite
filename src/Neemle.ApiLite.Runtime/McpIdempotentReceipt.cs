namespace Neemle.ApiLite;

// The structuredContent of a write that took a retry key: which entity the key resolved to, and whether this call
// replayed an earlier one instead of writing. A write that took no key has no receipt: For answers null, and the tool
// then carries no structuredContent at all.
public sealed record McpIdempotentReceipt(int SchemaVersion, string Type, string EntityType, Guid Id, bool Replayed)
{
    public const int Version = 1;

    public const string Discriminator = "idempotent_write";

    public static McpIdempotentReceipt? For(bool keyed, string entityType, Guid id, bool replayed) =>
        keyed ? new McpIdempotentReceipt(Version, Discriminator, entityType, id, replayed) : null;
}
