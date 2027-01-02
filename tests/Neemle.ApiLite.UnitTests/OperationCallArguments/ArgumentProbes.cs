using System.Globalization;
using Microsoft.AspNetCore.Routing.Patterns;
using Neemle.ApiLite.Generator;

namespace Neemle.ApiLite.Tests;

internal static class ArgumentProbes
{
    internal static IEnumerable<(string Rule, ArgumentRequest Request)> Of(
        ArgumentRequest valid, ApiGenerator.AParam p)
    {
        if (p is { Kind: "current", TypeFull: "System.Guid" })
            return [("subject", valid with { User = "alice" })];
        if (p.Kind is not ("route" or "query")) return [];
        return Parsed(valid, p).Concat(Counted(valid, p)).Concat(Omitted(valid, p)).Concat(Ruled(valid, p));
    }

    private static IEnumerable<(string Rule, ArgumentRequest Request)> Parsed(
        ArgumentRequest valid, ApiGenerator.AParam p)
    {
        if (p.QueryType is null or "string" or "multi") yield break;
        yield return ("parser", valid.Set(p.Name, "not-a-value"));
        if (p is { Kind: "route", QueryType: "decimal" }) yield return ("parser", valid.Set(p.Name, "1,000"));
        yield return ("padded", valid.Set(p.Name, " " + valid.Values.First(x => x.Name == p.Name).Value));
        if (p.QueryType is "double" or "float") yield return ("finite", valid.Set(p.Name, "NaN"));
        if (p.QueryType is "datetime" or "dateonly")
            foreach (var partial in new[] { "12:00", "01/02" })
                yield return ("dated", valid.Set(p.Name, partial));
    }

    private static IEnumerable<(string Rule, ArgumentRequest Request)> Counted(
        ArgumentRequest valid, ApiGenerator.AParam p)
    {
        var typed = p.QueryType is not (null or "string" or "multi");
        if (p.QueryRequired && (p.Kind == "query" || typed && Routed(valid.Route, p.Name)))
            yield return ("required", valid.Without(p.Name));
        if (p.Kind != "query" || p.QueryType == "multi") yield break;
        var sent = valid.Values.Where(x => x.Name == p.Name).Select(x => x.Value).DefaultIfEmpty("1").First();
        yield return ("repeated", valid.Set(p.Name, "1", "1"));
        yield return ("repeated", valid.Set(p.Name, sent, ""));
    }

    private static IEnumerable<(string Rule, ArgumentRequest Request)> Omitted(
        ArgumentRequest valid, ApiGenerator.AParam p)
    {
        var read = p.QueryType is not (null or "string" or "multi")
            || p.Doc is { HasCheckedConstraint: true } && p.QueryType != "multi";
        var left = p.Kind == "query"
            || RoutePatternFactory.Parse(valid.Route).GetParameter(p.Name) is { IsOptional: true, Default: null };
        if (read && left && !p.QueryRequired) yield return ("omitted", valid.Without(p.Name));
    }

    private static IEnumerable<(string Rule, ArgumentRequest Request)> Ruled(
        ArgumentRequest valid, ApiGenerator.AParam p)
    {
        if (p.Doc is not { HasCheckedConstraint: true } doc) yield break;
        foreach (var (rule, values) in Broken(doc)) yield return (rule, valid.Set(p.Name, values));
        if (p.QueryType == "multi" && !doc.Single && !doc.Values.IsDefaultOrEmpty)
            yield return ("Values", valid.Set(p.Name, doc.Values[0], "none-of-them"));
    }

    private static bool Routed(string route, string name) =>
        RoutePatternFactory.Parse(route).GetParameter(name) is { Default: null, IsOptional: false };

    private static IEnumerable<(string Rule, string[] Values)> Broken(ApiParamDoc doc)
    {
        if (!doc.Values.IsDefaultOrEmpty) yield return ("Values", ["none-of-them"]);
        if (doc.MinLength is { } fewest) yield return ("MinLength", [new string('a', fewest - 1)]);
        if (doc.MaxLength is { } longest) yield return ("MaxLength", [new string('a', longest + 1)]);
        if (doc.Minimum is { } least) yield return ("Minimum", [Text(least - (least % 1 == 0 ? 1 : 0.01))]);
        if (doc.Maximum is { } most) yield return ("Maximum", [Text(most + (most % 1 == 0 ? 1 : 0.01))]);
        if (doc.Format is not null) yield return ("Format", ["not-a-format"]);
        if (doc.Single) yield return ("Single", ["a", "a"]);
    }

    private static string Text(double value) => value.ToString(CultureInfo.InvariantCulture);
}
