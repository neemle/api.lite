using System;
using System.Collections.Generic;
using System.Linq;

namespace Neemle.ApiLite.Generator;

internal sealed class ProtocolTypeNames
{
    private readonly HashSet<string> differing;

    private ProtocolTypeNames(HashSet<string> differing) => this.differing = differing;

    internal static ProtocolTypeNames Of(IReadOnlyCollection<ProtocolContents> scope)
    {
        var requests = ById(scope.SelectMany(one => one.Requests));
        var results = ById(scope.SelectMany(one => one.Results));
        var both = requests.Keys.Where(results.ContainsKey).ToList();
        var differing = new HashSet<string>(
            both.Where(id => !Members(requests[id]).SequenceEqual(Members(results[id]))), StringComparer.Ordinal);
        while (both.Where(id => !differing.Contains(id) && Refers(requests[id], differing)).ToList()
            is { Count: > 0 } more)
            differing.UnionWith(more);
        return new ProtocolTypeNames(differing);
    }

    internal bool Differs(WireShape.Message message) => differing.Contains(message.Id);

    internal string Request(WireShape.Message message) =>
        Differs(message) ? ProtocolNames.Input(message.Name) : message.Name;

    private static Dictionary<string, WireShape.Message> ById(IEnumerable<WireShape.Message> messages) =>
        messages.GroupBy(one => one.Id, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

    private static IEnumerable<(string, WireShape.Value, bool, int?)> Members(WireShape.Message message) =>
        message.Members.OrderBy(member => member.Name, StringComparer.Ordinal)
            .Select(member => (member.Name, member.Value, member.Defaulted, member.Number));

    private static bool Refers(WireShape.Message message, HashSet<string> differing) =>
        message.Members.Any(member =>
            ProtocolContents.Chain(member.Value).Any(value => differing.Contains(value.Type)));
}
