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

    private const string Replaced = "behind a served tool that declares its own [McpAccess], that one replaces it";

    private static string? NotRead(PlacementCell cell) => cell switch
    {
        { Surface: Surface.Mcp, Kind: Kind.Access, Spot: Spot.Virtual or Spot.Abstract or Spot.Interface } => Replaced,
        { Kind: Kind.Gate, Declarer: Declarer.Nobody } => UndeclaredClass,
        { Home: Home.PlainLibrary, Spot: Spot.Unrelated } => Unpassed,
        { Home: Home.Library or Home.PlainLibrary, Spot: Spot.Unrelated, Kind: Kind.Gate,
            Declarer: not Declarer.Library }
            => Unpassed,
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
            var cell = new PlacementCell(surface, inLibrary ? Home.Library : Home.Host, kind, declarer, spot);
            yield return cell;
            if (inLibrary ? surface == Surface.Mcp
                    : spot is Spot.Virtual or Spot.Abstract or Spot.Interface or Spot.BaseType or Spot.InterfaceType)
                yield return cell with { Home = inLibrary ? Home.PlainLibrary : Home.HostOverLibraryBase };
        }
    }

    private static string Declarations(PlacementCell cell, Declarer assembly) =>
        cell.Declarer == assembly ? PlacementRun.Gates : "";

    private static readonly ConcurrentDictionary<string, PlacementRun.Unit> Built = new(StringComparer.Ordinal);

    private static PlacementRun.Unit Cached(string key, Func<PlacementRun.Unit> build) =>
        Built.GetOrAdd(key, _ => build());

    private static (PlacementRun.Unit Host, PlacementRun.Unit Member) Build(PlacementCell cell)
    {
        var source = new PlacementSource(cell);
        var references = new List<PlacementRun.Unit>();
        if (cell.Declarer == Declarer.Third)
            references.Add(Cached("third", () => PlacementRun.Build("Third", PlacementRun.Model + PlacementRun.Gates)));
        var hosting = cell.Surface == Surface.Mcp ? "[McpToolHost] public partial class Host : McpHost;\n" : "";
        var head = PlacementRun.Model + Declarations(cell, Declarer.Host);
        return cell.InLibrary
            ? OverLibrary(cell, source, head + hosting, references)
            : InHost(cell, source, head + source.Attributes + hosting, references);
    }

    private static (PlacementRun.Unit Host, PlacementRun.Unit Member) OverLibrary(
        PlacementCell cell, PlacementSource source, string head, List<PlacementRun.Unit> references)
    {
        var written = PlacementRun.Model + Declarations(cell, Declarer.Library) + source.Attributes + source.Bases
            + source.Member;
        var library = cell.Home == Home.PlainLibrary
            ? PlacementRun.Library("Lib", written)
            : PlacementRun.Build("Lib", written);
        return library.Errors.Length > 0
            ? (library, library)
            : (PlacementRun.Build("Host", head, [library, .. references]), library);
    }

    private static (PlacementRun.Unit Host, PlacementRun.Unit Member) InHost(
        PlacementCell cell, PlacementSource source, string head, List<PlacementRun.Unit> references)
    {
        var bases = source.Bases;
        if (cell.Home == Home.HostOverLibraryBase)
        {
            references.Add(PlacementRun.Library("Bases", bases));
            bases = "";
        }

        var host = PlacementRun.Build("Host", head + bases + source.Member, [.. references]);
        return (host, host);
    }

    private static async Task<(bool Ran, bool Asked, string Seen)> Call(
        PlacementCell cell, PlacementRun.Unit host, PlacementRun.Unit member)
    {
        var loaded = new PlacementRun.Loaded(host);
        var seen = cell.Surface == Surface.Rest ? await Rest(cell, member, loaded) : await Mcp(cell, host, loaded);
        var ran = seen.Contains("ran", StringComparison.Ordinal);
        return (ran, Checked(cell, loaded, seen), seen + " [" + string.Join(",", loaded.Asked) + "]");
    }

    private static string? Signed(PlacementCell cell) => cell.Kind == Kind.Authorize ? null : Caller;

    private static async Task<string> Rest(PlacementCell cell, PlacementRun.Unit member, PlacementRun.Loaded loaded)
    {
        var body = cell.Spot >= Spot.BodyType
            ? $$"""{"name":"{{(cell.Kind == Kind.CurrentUser ? Supplied : "n")}}"}""" : null;
        var route = cell.Kind is Kind.Gate or Kind.Permission ? "/a/{tenantId}/x" : "/a/x";
        var query = $"?userId={Supplied}&tenantId={Tenant}";
        var answer = await loaded.RestAsync(member, route, Signed(cell), query, body);
        return answer.Status + " " + answer.Text;
    }

    private static async Task<string> Mcp(PlacementCell cell, PlacementRun.Unit host, PlacementRun.Loaded loaded)
    {
        var answer = await loaded.McpAsync(host, "a.x", Arguments(cell, true), Signed(cell));
        if (cell.Kind == Kind.CurrentUser && answer.IsError)
            answer = await loaded.McpAsync(host, "a.x", Arguments(cell, false), Signed(cell));
        return answer.IsError + " " + answer.Text;
    }

    private static bool Checked(PlacementCell cell, PlacementRun.Loaded loaded, string seen)
    {
        var ran = seen.Contains("ran", StringComparison.Ordinal);
        var refused = cell.Surface == Surface.Rest ? "401" : "True";
        return cell.Kind switch
        {
            Kind.Authorize => !ran && seen.StartsWith(refused, StringComparison.Ordinal),
            Kind.CurrentUser => seen.Contains("ran:" + Caller, StringComparison.Ordinal),
            Kind.Access => loaded.Asked.Contains("reach"),
            Kind.Permission => !ran && loaded.Asked.Contains("permission:p"),
            _ => !ran && loaded.Asked.Contains("keep"),
        };
    }

    private static string Arguments(PlacementCell cell, bool supplied)
    {
        var arguments = new List<string>();
        if (cell.Kind is Kind.Gate or Kind.Permission) arguments.Add($"\"tenantId\":\"{Tenant}\"");
        else if (cell.Kind == Kind.Access) arguments.Add($"\"target\":\"{Tenant}\"");
        else if (cell.Kind == Kind.CurrentUser && supplied) arguments.Add($"\"userId\":\"{Supplied}\"");
        if (cell.Spot is Spot.BodyType or Spot.BodyProperty or Spot.BodyInterface) arguments.Add("\"name\":\"n\"");
        if (cell.Spot == Spot.BodyMember && (cell.Kind != Kind.CurrentUser || supplied))
            arguments.Add($"\"name\":\"{(cell.Kind == Kind.CurrentUser ? Supplied : "n")}\"");
        return "{" + string.Join(",", arguments) + "}";
    }

    private static async Task<string?> Problem(PlacementCell cell)
    {
        var (host, member) = Build(cell);
        var errors = host.Errors;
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
