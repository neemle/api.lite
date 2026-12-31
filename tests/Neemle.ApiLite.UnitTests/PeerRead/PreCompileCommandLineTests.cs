using System.Xml.Linq;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-40: on Windows a directory ends in a backslash, and a backslash before a closing quote escapes the quote, so
// the arguments after it run together (PRECOMPILE006).
[Trait("Layer", "Unit")]
public sealed class PreCompileCommandLineTests
{
    [Fact(DisplayName = "[APIL-40] no quoted argument of the runner's command ends with a directory")]
    public void The_runner_command_quotes_no_bare_directory()
    {
        var targets = XDocument.Load(
            LibraryTree.Path("src", "Neemle.ApiLite", "assets", "Neemle.ApiLite.targets"));

        var command = targets.Descendants("Exec").Select(e => e.Attribute("Command")!.Value)
            .Single(c => c.Contains("$(_ApiLiteRunnerDll)", StringComparison.Ordinal));

        Assert.Contains("$(_ApiLiteGenDir)", command, StringComparison.Ordinal);
        Assert.DoesNotContain("Dir)\"", command, StringComparison.Ordinal);
    }
}
