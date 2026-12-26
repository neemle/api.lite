namespace Neemle.ApiLite.Generator;

// Where the value a rule checks sits in its member (APIL-113, OQ-018): the member itself, or the value inside an
// Optional<T> or a Clearable<T>, which is checked only when the wrapper holds one. The reader sets it once, from the
// member's type; the emitter's presence guard is the one place that turns it into code.
internal enum ValidationPresence
{
    Plain,
    OptionalInner,
    ClearableInner,
}

internal sealed record ValidationRule(
    string Kind, string Member, string Wire, EquatableArray<string> Args, string Template, string Code,
    ValidationPresence Presence = ValidationPresence.Plain, string Rest = "")
{
    internal bool Prefixed { get; init; }

    internal string Callee { get; init; } = "Validate";

    internal bool Pathless { get; init; }

    internal bool Detached { get; init; }

    // The rule as a collecting method writes it (list mode): its field is the path the sink holds.
    internal bool Listed { get; init; }

    internal bool OfElements => Kind == ValidationKinds.ValidKind && Args[1].Length > 0;

    internal bool RefusesNull => OfElements && Args[2] != ValidTargets.ElementNullable;
}
