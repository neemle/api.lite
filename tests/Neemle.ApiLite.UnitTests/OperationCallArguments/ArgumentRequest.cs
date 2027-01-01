using Microsoft.Extensions.Primitives;

namespace Neemle.ApiLite.Tests;

internal sealed record ArgumentRequest(string Action, string Route)
{
    public IReadOnlyList<(string Name, string Value)> Values { get; init; } = [];

    public string Refuse { get; init; } = "";

    public string? User { get; init; } = ArgumentRun.User;

    public ArgumentRequest With(string values) => this with
    {
        Values =
        [
            .. values.Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Split('=', 2))
                .Select(x => (x[0], x[1])),
        ],
    };

    public ArgumentRequest Without(string name) =>
        this with { Values = [.. Values.Where(x => x.Name != name)] };

    public ArgumentRequest Set(string name, params string[] values) =>
        this with { Values = [.. Without(name).Values, .. values.Select(x => (name, x))] };

    public Dictionary<string, StringValues> Grouped(StringComparer comparer) =>
        Values.GroupBy(x => x.Name, comparer)
            .ToDictionary(x => x.Key, x => new StringValues(x.Select(y => y.Value).ToArray()), comparer);
}
