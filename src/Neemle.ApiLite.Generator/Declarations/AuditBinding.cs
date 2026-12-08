using System.Collections.Generic;

namespace Neemle.ApiLite.Generator;

internal sealed record AuditBinding(EquatableArray<AuditParameter> Parameters, IReadOnlyList<string> Issues)
{
    internal static AuditBinding Refused(string issue) => new(EquatableArray<AuditParameter>.Empty, [issue]);
}
