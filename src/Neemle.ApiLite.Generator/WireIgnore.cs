using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace Neemle.ApiLite.Generator;

// The ignore attributes a build reads, in the order its codec reads them (Names), and how the JSON path of the build
// reads them across an override chain (PerDeclaration). json.lite folds an override chain into ONE slot and lets the
// most derived declaration that carries an ignore attribute decide (WireMembers.Ignore); System.Text.Json, the path
// ApiLiteJson=stj keeps for one release, reads the attributes of the declaration a property is, and an override with
// none is not ignored. A schema and a manifest of the members describe the path the build serves, so they ask here.
// It lists its names, so a caller that only needs them spreads or converts it.
internal readonly record struct WireIgnore(EquatableArray<string> Names, bool PerDeclaration) : IReadOnlyList<string>
{
    internal static readonly WireIgnore Default = new(WireMembers.DefaultIgnoreNames, false);

    public int Count => Names.Count;

    public string this[int index] => Names[index];

    public static implicit operator ImmutableArray<string>(WireIgnore ignore) => ignore.Names;

    public IEnumerator<string> GetEnumerator() => Names.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
