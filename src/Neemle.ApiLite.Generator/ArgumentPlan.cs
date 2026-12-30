namespace Neemle.ApiLite.Generator;

// What an argument of an action is, decided by the action's declarations alone.
internal enum ArgumentRole
{
    Scalar,
    Set,
    ThreeState,
    Map,
    ShapeSet,

    // Supplied by the framework and never sent: [CurrentUser], [CurrentPat] and the request's CancellationToken.
    Caller,
    Pat,
    Token,

    // It cannot be taken: the plan ends here and Refusal is the text of the diagnostic.
    Refused,
}

// Why a body member must be sent although its read takes an absent value.
internal enum ArgumentDemand
{
    None,

    // A list member whose type takes no null.
    List,

    // A member marked required whose type may be null.
    Marked,
}

// APIL-220: the arguments of an action in the order they are read, one for a parameter and one for each member of a
// body parameter. It is a value (two reads of one action are equal) and it holds no Roslyn symbol.
internal sealed record ArgumentPlan(EquatableArray<ArgumentPlan.Entry> Entries)
{
    internal sealed record Entry(
        ArgumentRole Role, int Ordinal, string Slot, string Name, string Type, string? Member = null,
        bool Required = false, bool Nullable = false, ArgumentDemand Demand = ArgumentDemand.None,
        ApiParamDoc? Doc = null, EquatableArray<ValidationRule> Rules = default, bool Validated = false,
        string? Refusal = null);
}
