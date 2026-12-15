using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class RemedyRun
{
    internal const string Signed = "00000000-0000-0000-0000-000000000009";

    internal const string Id = "00000000-0000-0000-0000-0000000000a1";

    internal const string Users = "[assembly: ApiLiteModel(\"userId\", typeof(Guid), typeof(K.Access), "
        + "Reach = \"Other\")]\n";

    internal const string Roles = "[assembly: ApiLiteModel(\"roleId\", typeof(Guid), typeof(K.Access), "
        + "Reach = \"Keep\")]\n";

    internal const string Hosting = "[McpToolHost] public partial class Host : McpHost;\n";

    internal const string Ran = "Task.FromResult(Results.Text(\"ran\"))";

    internal const string Done = "Task.FromResult(Outcome<Thing>.Ok(new Thing(\"ran\")))";

    internal const string Tool = "[McpTool(\"a.x\", Description = \"d\", Mask = \"m\", View = typeof(View), "
        + "Serialized = typeof(Json))] ";

    internal static string Controller(string name, string prefix, string route, string parameters) =>
        $"[ApiController(\"{prefix}\")] public class {name} {{ [Authorize] [Get(\"{route}\")] "
        + $"public Task<IResult> Get({parameters}) => {Ran}; }}\n";

    internal static PlacementRun.Unit Declaring(string name, string declarations) =>
        Clean(PlacementRun.Build(name, declarations));

    internal static PlacementRun.Unit Clean(PlacementRun.Unit unit)
    {
        Assert.Empty(unit.Errors);
        return unit;
    }

    internal static void Refused(PlacementRun.Unit unit, params string[] errors) => Assert.Equal(
        errors.Order(StringComparer.Ordinal), unit.Errors.Order(StringComparer.Ordinal));

    internal static async Task Rest(
        PlacementRun.Unit host, PlacementRun.Unit member, string route, int status, string asked)
    {
        var loaded = new PlacementRun.Loaded(Clean(host));

        var answer = await loaded.RestAsync(member, route, Signed);

        Assert.Equal(status + " [" + asked + "]", answer.Status + " [" + string.Join(",", loaded.Asked) + "]");
    }

    internal static async Task Anonymous(PlacementRun.Unit host, string route, int status)
    {
        var loaded = new PlacementRun.Loaded(Clean(host));

        var answer = await loaded.RestAsync(host, route, null, body: "{\"name\":\"n\"}");

        Assert.Equal(status, answer.Status);
    }

    internal static async Task Mcp(PlacementRun.Unit host, string arguments, string asked)
    {
        var loaded = new PlacementRun.Loaded(Clean(host));

        await loaded.McpAsync(host, "a.x", arguments, Signed);

        Assert.Equal(asked, string.Join(",", loaded.Asked));
    }
}
