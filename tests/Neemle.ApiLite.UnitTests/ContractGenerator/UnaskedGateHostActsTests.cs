using Microsoft.CodeAnalysis;
using Xunit;
using static Neemle.ApiLite.Tests.ServedLibraryTests;
using static Neemle.ApiLite.Tests.UnaskedGateTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class UnaskedGateHostActsTests
{
    private const string Matched = "it derives from the gate attribute [LibGate], and a gate is matched by its exact "
        + "class; ";

    private const string Wide = "public sealed class WideGateAttribute : LibGateAttribute { } ";

    private const string Action = "[ApiController(\"a\")] public class Api { [Authorize] [Get(\"x\")] [WideGate] "
        + "public Task Run() => Task.CompletedTask; } ";

    private const string Tool = "public class Tools { [McpTool(\"l.run\")] [WideGate] "
        + "public Task Run() => Task.CompletedTask; } ";

    private const string Both = "[ApiController(\"b\")] public class Both { [Authorize] [Get(\"y\")] "
        + "[McpTool(\"l.both\")] [WideGate] public Task Run() => Task.CompletedTask; } ";

    private const string LibraryRemedy = "assembly Lib must declare it with [assembly: ApiLiteGate] or apply [LibGate]";

    private const string HostRemedy = "declare it with [assembly: ApiLiteGate] or apply [LibGate]";

    private static string Never(string carrier, string why) =>
        $"{carrier} (assembly Lib): the gate attribute [WideGate] is never asked: {why}";

    private static string[] Told(string types) => [.. Reported(
        Compile(Source(HostsTools, LibraryGate), Image(Library(Wide + types)))).Select(Message).Order()];

    [Fact(DisplayName = "[APIL-186] a derived gate on a referenced tool is told the host remedy even when the same "
        + "library has a REST action, and the action keeps the library remedy")]
    public void The_remedy_follows_the_served_method_and_not_the_assembly()
    {
        var told = Told(Action + Tool);

        Assert.Equal(
            [
                Never("Api.Run", Matched + "assembly Lib must declare it with [assembly: ApiLiteGate] or apply "
                    + "[LibGate]" + Reference),
                Never("Tools.Run", Matched + "declare it with [assembly: ApiLiteGate] or apply [LibGate]"),
            ],
            told);
    }

    [Fact(DisplayName = "[APIL-186] a library with the tool only, and a library with the action only, are told as "
        + "before")]
    public void A_library_with_one_kind_is_told_as_before()
    {
        Assert.Equal(
            [Never("Tools.Run", Matched + "declare it with [assembly: ApiLiteGate] or apply [LibGate]")], Told(Tool));
        Assert.Equal(
            [
                Never("Api.Run", Matched + "assembly Lib must declare it with [assembly: ApiLiteGate] or apply "
                    + "[LibGate]" + Reference),
            ],
            Told(Action));
    }

    [Fact(DisplayName = "[APIL-186] a method served as a REST action and as a tool is told the library remedy, alone "
        + "and beside a tool of its own library")]
    public void A_method_served_as_both_is_told_the_library_remedy()
    {
        Assert.Equal([Never("Both.Run", Matched + LibraryRemedy + Reference)], Told(Both));
        Assert.Equal(
            [
                Never("Both.Run", Matched + LibraryRemedy + Reference),
                Never("Tools.Run", Matched + HostRemedy),
            ],
            Told(Both + Tool));
    }
}
