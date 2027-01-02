using System;
using System.Collections.Generic;
using System.Linq;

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
        string? Refusal = null, string? Default = null)
    {
        internal bool Sent =>
            Role is not (ArgumentRole.Caller or ArgumentRole.Pat or ArgumentRole.Token or ArgumentRole.Refused);
    }

    // The flat names that more than one sent argument takes, in ordinal order, each with the slots that take it.
    // spelled gives the names one argument is sent under; a slot is listed once for each time it takes the name.
    internal IReadOnlyList<IGrouping<string, string>> Twice(Func<Entry, IEnumerable<string>> spelled) =>
        [.. Entries.Where(x => x.Sent)
            .SelectMany(spelled, (entry, name) => (entry.Slot, Name: name))
            .GroupBy(x => x.Name, x => x.Slot, StringComparer.Ordinal)
            .Where(x => x.Count() > 1)
            .OrderBy(x => x.Key, StringComparer.Ordinal)];
}
