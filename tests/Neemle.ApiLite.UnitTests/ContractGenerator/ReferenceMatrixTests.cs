using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.ServedLibraryTests;
using static Neemle.ApiLite.Tests.UnaskedGateTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ReferenceMatrixTests
{
    private const string GateClasses = "public sealed class WideAttribute : LibGateAttribute { } ";

    private const string OnType = "{A} {C} public class X { {S} }";

    private const string Unserved = "{C} public class X { {S} {A} public Task Other() => Task.CompletedTask; }";

    private const string Ctor = "{C} public class X { {A} public X() { } {S} }";

    private const string CtorParameter = "{C} public class X { public X({A} Guid s) { } {S} }";

    private const string Parameter = "{C} public class X { {P} public Task Run({A} Guid id) => Task.CompletedTask; }";

    private const string Return = "{C} public class X { {P} {A} public Task Run() => Task.CompletedTask; }";

    private const string OtherParameter =
        "{C} public class X { {S} public Task Other({A} Guid g) => Task.CompletedTask; }";

    public static IEnumerable<object[]> Cells()
    {
        (string Id, string Shape, string Head, string Attribute, bool Reached)[] cells =
        [
            ("gate on a type", OnType, "", "[LibGate]", true),
            ("gate on an unserved method", Unserved, "", "[LibGate]", false),
            ("gate on a constructor", Ctor, "", "[LibGate]", true),
            ("gate on a constructor parameter", CtorParameter, "", "[LibGate]", true),
            ("gate on a served parameter", Parameter, "", "[LibGate]", true),
            ("gate on a return value", Return, "", "[return: LibGate]", true),
            ("gate on the assembly", OnType, "[assembly: LibGate] ", "", true),
            ("gate on the module", OnType, "[module: LibGate] ", "", true),
            ("derived gate on a type", OnType, "", "[Wide]", true),
            ("derived gate on an unserved method", Unserved, "", "[Wide]", false),
            ("derived gate on the assembly", OnType, "[assembly: Wide] ", "", true),
            ("permission on an unserved method", Unserved, "", "[RequirePermission(\"p\")]", false),
            ("current user on a constructor parameter", CtorParameter, "", "[CurrentUser]", true),
            ("current pat on a constructor parameter", CtorParameter, "", "[CurrentPat]", true),
            ("current user on an unserved parameter", OtherParameter, "", "[CurrentUser]", false),
            ("authorize on an unserved method", Unserved, "", "[Authorize]", false),
        ];
        foreach (var rest in new[] { false, true })
            foreach (var cell in cells)
                yield return [(rest ? "REST " : "tool ") + cell.Id, rest, cell.Shape, cell.Head, cell.Attribute,
                    cell.Reached];
    }

    private static string Fill(string shape, bool rest, string attribute)
    {
        var serve = rest ? "[Authorize] [Get(\"x\")] " : "[McpTool(\"l.run\")] ";
        var header = rest ? "[ApiController(\"a\")]" : "";
        var served = serve + "public Task Run() => Task.CompletedTask;";
        return shape.Replace("{S}", served, StringComparison.Ordinal).Replace("{P}", serve, StringComparison.Ordinal)
            .Replace("{C}", header, StringComparison.Ordinal).Replace("{A}", attribute, StringComparison.Ordinal);
    }

    private static string[] Referenced(string types, string head, bool rest)
    {
        var library = Image(Library(GateClasses + types, head));
        return [.. Reported(Compile(Source(rest ? "" : HostsTools, LibraryGate), library)).Select(Message)];
    }

    private static string[] Own(string types, string head, bool rest) => [.. Reported(Compile(Source(
        (rest ? "" : HostsTools) + "public class LibGateAttribute : System.Attribute { } " + GateClasses + types,
        LibraryGate + head))).Select(Message)];

    [Theory(DisplayName = "[SEC][APIL-199] matrix: every carrier kind and attribute family of a reference that "
        + "reaches APILITE063 names the assembly and a remedy that builds; the own twin names neither")]
    [MemberData(nameof(Cells))]
    public void A_cell_of_the_matrix(
        string id, bool rest, string shape, string head, string attribute, bool reached)
    {
        var referenced = Referenced(Fill(shape, rest, attribute), head, rest);
        var own = Own(Fill(shape, rest, attribute), head, rest);

        Assert.Equal(reached, referenced.Length > 0);
        Assert.All(referenced, m => Assert.Contains("(assembly Lib", m, StringComparison.Ordinal));
        Assert.All(referenced, m => Assert.Matches("remove the reference( to Lib)?$", m));
        Assert.Empty(Referenced(Fill(shape, rest, ""), "", rest));
        Assert.NotEmpty(own);
        Assert.All(own, m => Assert.DoesNotContain("(assembly", m, StringComparison.Ordinal));
        Assert.All(own, m => Assert.DoesNotContain("fix that assembly", m, StringComparison.Ordinal));
        Assert.NotEmpty(id);
    }
}
