namespace Neemle.ApiLite.Tests;

internal static class GateParity
{
    internal static IReadOnlyList<(string From, string To)> Names(HostShape from, HostShape to)
    {
        var target = to.Pairs().ToDictionary(pair => pair.Name, pair => pair.Value, StringComparer.Ordinal);
        return [.. from.Pairs()
            .Where(pair => target.ContainsKey(pair.Name) && target[pair.Name] != pair.Value)
            .Select(pair => (pair.Value, target[pair.Name]))
            .OrderByDescending(pair => pair.Value.Length)];
    }

    internal static string Renamed(string text, HostShape from, HostShape to) =>
        Names(from, to).Aggregate(
            text, (current, name) => current.Replace(name.From, name.To, StringComparison.Ordinal));

    internal static string[] Differences(string expected, string actual)
    {
        var left = expected.Split('\n');
        var right = actual.Split('\n');
        return [.. Enumerable.Range(0, Math.Max(left.Length, right.Length))
            .Where(i => Line(left, i) != Line(right, i))
            .Take(12)
            .Select(i => $"{i + 1}: [{Line(left, i)}] vs [{Line(right, i)}]")];
    }

    internal static IReadOnlyDictionary<string, string> Renamed(GateBuild build, HostShape to) =>
        build.Generated.ToDictionary(
            file => Renamed(file.Key, build.Shape, to), file => Renamed(file.Value, build.Shape, to),
            StringComparer.Ordinal);

    private static string Line(string[] lines, int index) => index < lines.Length ? lines[index].Trim() : "";
}
