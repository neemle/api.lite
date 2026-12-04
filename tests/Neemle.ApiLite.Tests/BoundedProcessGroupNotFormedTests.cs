// APIL-33 (D1): when the process group does not form, Start fails with the message that says so. The group is made not
// to form by a probe the test hands in (the real group of a child of this host always forms), and the command is one
// that exits at once, so the wait for the group ends at once too.
using System.Diagnostics;
using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class BoundedProcessGroupNotFormedTests
{
    [Fact(DisplayName = "a group that does not form fails with the 'did not form' message that names the group")]
    public void A_group_that_does_not_form_is_reported_by_its_own_message()
    {
        var start = new ProcessStartInfo("true");

        var failure = Assert.Throws<InvalidOperationException>(
            () => BoundedProcess.Start(start, "group-not-formed probe", null, _ => false));
        try
        {
            Assert.Contains("group-not-formed probe: setsid did not form process group ", failure.Message);
            Assert.Matches(@"process group \d+ in time\.$", failure.Message);
        }
        finally
        {
            // The sentinel of the group that was never seen is left running: stop it by the group the message names.
            if (Regex.Match(failure.Message, @"process group (\d+)") is { Success: true } id)
                new ProcessGroup(int.Parse(id.Groups[1].Value)).Kill();
        }
    }
}
