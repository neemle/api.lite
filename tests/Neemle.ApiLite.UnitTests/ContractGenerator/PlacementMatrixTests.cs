using System.Collections.Concurrent;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PlacementMatrixTests
{
    private const string Caller = "00000000-0000-0000-0000-000000000009";

    private const string Supplied = "00000000-0000-0000-0000-0000000000ee";

    private const string Tenant = "00000000-0000-0000-0000-0000000000a1";

    private const string UndeclaredClass = "a class that no assembly declares with [assembly: ApiLiteGate] is no gate";

    private const string BaseClass = "[Authorize] on a base class is not inherited";

    private const string UnservedAuthorize = "[Authorize] where no served call passes: nothing runs without it";

    private const string Unpassed = "a declaration of a reference that no served call passes through";

    private static string? NotRead(PlacementCell cell) => cell switch
    {
        { Kind: Kind.Gate, Declarer: Declarer.Nobody } => UndeclaredClass,
        { InLibrary: true, Plain: true, Spot: Spot.Unrelated, Kind: not Kind.Access } => Unpassed,
        { InLibrary: true, Spot: Spot.Unrelated, Kind: Kind.Gate, Declarer: not Declarer.Library } => Unpassed,
        { Kind: Kind.Authorize, Spot: Spot.BaseType } => BaseClass,
        { Kind: Kind.Authorize, Spot: Spot.Unrelated } => UnservedAuthorize,
        _ => null,
    };

    private static bool Writable(Kind kind, Spot spot) => kind switch
    {
        Kind.Gate => true,
        Kind.Permission or Kind.Access => spot is Spot.Served or Spot.Virtual or Spot.Abstract or Spot.Interface
            or Spot.Below or Spot.Unrelated,
        Kind.Authorize => spot is Spot.Served or Spot.Virtual or Spot.Abstract or Spot.Interface or Spot.Below
            or Spot.Type or Spot.BaseType or Spot.Deriving or Spot.Unrelated,
        _ => spot is Spot.Served or Spot.Virtual or Spot.Abstract or Spot.Interface or Spot.Below or Spot.Unrelated
            or Spot.BodyMember,
    };

    private static IEnumerable<Declarer> Declarers(Kind kind, bool inLibrary) => kind != Kind.Gate
        ? [Declarer.Host]
        : Enum.GetValues<Declarer>().Where(d => inLibrary || d != Declarer.Library);

    private static IEnumerable<PlacementCell> Cells(Surface surface, Kind kind)
    {
        foreach (var inLibrary in new[] { false, true })
        foreach (var declarer in Declarers(kind, inLibrary))
        foreach (var spot in Enum.GetValues<Spot>().Where(s => Writable(kind, s)))
        {
            var cell = new PlacementCell(surface, inLibrary, kind, declarer, spot);
            yield return cell;
            if (inLibrary ? surface == Surface.Mcp
                    : spot is Spot.Virtual or Spot.Abstract or Spot.Interface or Spot.BaseType or Spot.InterfaceType)
                yield return cell with { Plain = true };
        }
    }

    private static string Declarations(PlacementCell cell, Declarer assembly) =>
        cell.Declarer == assembly ? PlacementRun.Gates : "";

    private static readonly ConcurrentDictionary<string, PlacementRun.Unit> Built = new(StringComparer.Ordinal);

    private static PlacementRun.Unit Cached(string key, Func<PlacementRun.Unit> build) =>
        Built.GetOrAdd(key, _ => build());

    private static (PlacementRun.Unit Host, PlacementRun.Unit Member, string[] Errors) Build(PlacementCell cell)
    {
        var source = new PlacementSource(cell);
        var references = new List<PlacementRun.Unit>();
        if (cell.Declarer == Declarer.Third)
            references.Add(Cached("third", () => PlacementRun.Build("Third", PlacementRun.Model + PlacementRun.Gates)));
        var hosting = cell.Surface == Surface.Mcp ? "[McpToolHost] public partial class Host : McpHost;\n" : "";
        var head = PlacementRun.Model + Declarations(cell, Declarer.Host);
        if (cell.InLibrary)
        {
            var written = PlacementRun.Model + Declarations(cell, Declarer.Library) + source.Attributes + source.Bases
                + source.Member;
            var library = cell.Plain
                ? PlacementRun.Library("Lib", written)
                : PlacementRun.Build("Lib", written);
            if (library.Errors.Length > 0) return (library, library, library.Errors);
            var host = PlacementRun.Build("Host", head + hosting, [library, .. references]);
            return (host, library, host.Errors);
        }

        var bases = source.Bases;
        if (cell.Plain)
        {
            references.Add(PlacementRun.Library("Bases", bases));
            bases = "";
        }

        var own = PlacementRun.Build("Host", head + source.Attributes + hosting + bases + source.Member, [.. references]);
        return (own, own, own.Errors);
    }

    private static async Task<(bool Ran, bool Asked, string Seen)> Call(
        PlacementCell cell, PlacementRun.Unit host, PlacementRun.Unit member)
    {
        var loaded = new PlacementRun.Loaded(host);
        var question = cell.Kind switch
        {
            Kind.Gate => "keep",
            Kind.Permission => "permission:p",
            _ => "reach",
        };
        var caller = cell.Kind == Kind.Authorize ? null : Caller;
        var body = cell.Spot >= Spot.BodyType
            ? $$"""{"name":"{{(cell.Kind == Kind.CurrentUser ? Supplied : "n")}}"}""" : null;
        string seen;
        if (cell.Surface == Surface.Rest)
        {
            var route = cell.Kind is Kind.Gate or Kind.Permission ? "/a/{tenantId}/x" : "/a/x";
            var answer = await loaded.RestAsync(member, route, caller, $"?userId={Supplied}&tenantId={Tenant}", body);
            seen = answer.Status + " " + answer.Text;
        }
        else
        {
            var answer = await loaded.McpAsync(host, "a.x", Arguments(cell, true), caller);
            if (cell.Kind == Kind.CurrentUser && answer.IsError)
                answer = await loaded.McpAsync(host, "a.x", Arguments(cell, false), caller);
            seen = answer.IsError + " " + answer.Text;
        }

        var ran = seen.Contains("ran", StringComparison.Ordinal);
        var asked = cell.Kind switch
        {
            Kind.Authorize => !ran && seen.StartsWith(cell.Surface == Surface.Rest ? "401" : "True", StringComparison.Ordinal),
            Kind.CurrentUser => seen.Contains("ran:" + Caller, StringComparison.Ordinal),
            Kind.Access => loaded.Asked.Contains(question),
            _ => !ran && loaded.Asked.Contains(question),
        };
        return (ran, asked, seen + " [" + string.Join(",", loaded.Asked) + "]");
    }

    private static string Arguments(PlacementCell cell, bool supplied)
    {
        var arguments = new List<string>();
        if (cell.Kind is Kind.Gate or Kind.Permission or Kind.Access) arguments.Add($"\"tenantId\":\"{Tenant}\"");
        else if (cell.Kind == Kind.CurrentUser && supplied) arguments.Add($"\"userId\":\"{Supplied}\"");
        if (cell.Spot is Spot.BodyType or Spot.BodyProperty or Spot.BodyInterface) arguments.Add("\"name\":\"n\"");
        if (cell.Spot == Spot.BodyMember && (cell.Kind != Kind.CurrentUser || supplied))
            arguments.Add($"\"name\":\"{(cell.Kind == Kind.CurrentUser ? Supplied : "n")}\"");
        return "{" + string.Join(",", arguments) + "}";
    }

    private static async Task<string?> Problem(PlacementCell cell)
    {
        var (host, member, errors) = Build(cell);
        var listed = NotRead(cell);
        if (errors.Length > 0)
        {
            var foreign = errors.FirstOrDefault(e => !e.StartsWith("APILITE", StringComparison.Ordinal));
            if (foreign is not null) return $"{cell}: the fixture does not build: {foreign}";
            return listed is null ? null : $"{cell}: listed as not read, but the build fails: {errors[0]}";
        }

        var (ran, asked, seen) = await Call(cell, host, member);
        if (!ran && !asked) return $"{cell}: neither ran nor was asked: {seen}";
        if (asked) return listed is null ? null : $"{cell}: listed as not read, but it is asked: {seen}";
        return listed is null ? $"{cell}: SILENT: {seen}" : null;
    }

    public static TheoryData<Surface, Kind> Groups()
    {
        var data = new TheoryData<Surface, Kind>();
        foreach (var surface in Enum.GetValues<Surface>())
        foreach (var kind in Enum.GetValues<Kind>())
            data.Add(surface, kind);
        return data;
    }

    [Theory(DisplayName = "[SEC][APIL-199] every place a developer can write an access declaration fails the build, "
        + "asks the check or is on the not-read list")]
    [MemberData(nameof(Groups))]
    public async Task Every_placement_is_refused_asked_or_listed(Surface surface, Kind kind)
    {
        var problems = new List<string>();
        foreach (var cell in Cells(surface, kind))
            if (await Problem(cell) is { } problem)
                problems.Add(problem);

        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }
}
