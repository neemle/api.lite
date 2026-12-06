namespace Neemle.ApiLite.Generator;

// What an ignore attribute's condition makes of a member, decided as the codec decides it: by the NAME of the enum
// field the condition's constant stands for, never by the constant's number (an enum of the consumer's own may number
// Always as 7).
internal enum IgnoreKind
{
    // No ignore attribute, or a condition that leaves the member in (Never, a field the codec does not know).
    None,

    // Left out of every object the codec writes.
    Always,

    // Left out while it is null.
    WhenWritingNull,

    // Left out while it holds its default.
    WhenWritingDefault,
}
