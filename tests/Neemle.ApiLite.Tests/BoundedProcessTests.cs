// APIL-29: the deadline harness of the pack-clean tests' nested process. The setting is checked before anything starts,
// the process leads its own group, a timeout kills the whole group and fails with the partial output, and a normal run
// returns its exit code and output.
// The processes are /bin/sh scripts; the stages run these tests in the Linux test container.
using System.Diagnostics;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class BoundedProcessTests
{
    [Theory]
    [InlineData(null, 180)]
    [InlineData("", 180)]
    [InlineData("1", 1)]
    [InlineData("180", 180)]
    [InlineData("900", 900)]
    public void A_valid_setting_or_none_gives_the_deadline(string? setting, int expected)
        => Assert.Equal(expected, BoundedProcess.TimeoutSeconds(setting));

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("100000")]
    [InlineData("901")]
    [InlineData("+5")]
    [InlineData(" 5")]
    [InlineData("1.5")]
    [InlineData("99999999999999999999")]
    public void An_invalid_setting_is_refused_before_the_process_starts(string setting)
    {
        var marker = Path.Combine(Path.GetTempPath(), "apil29-never-" + Guid.NewGuid().ToString("N"));

        var refusal = Assert.Throws<InvalidOperationException>(
            () => BoundedProcess.Start(Shell($"touch '{marker}'"), "probe", setting));

        Assert.Contains(BoundedProcess.TimeoutVariable, refusal.Message);
        Assert.Contains("'" + setting + "'", refusal.Message);
        Assert.False(File.Exists(marker), "the process started although its deadline setting was invalid");
    }

    [Fact]
    public void A_timeout_kills_the_whole_group_and_fails_with_the_partial_output()
    {
        // The script prints a line to each stream, leaves a child holding both pipes open, and never ends by itself.
        using var process = BoundedProcess.Start(
            Shell("echo partial-output-line; echo partial-error-line >&2; sleep 300 & wait"), "probe script", "1");
        // Both lines are read before the deadline starts counting, however loaded the machine is.
        Assert.True(
            Eventually(() => process.Output.Contains("partial-output-line\n", StringComparison.Ordinal)
                && process.Output.Contains("partial-error-line\n", StringComparison.Ordinal)),
            "the script's lines did not arrive: " + process.Output);

        var clock = Stopwatch.StartNew();
        var timeout = Assert.Throws<SubprocessTimeoutException>(() => process.WaitForExit());

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), "the timeout took " + clock.Elapsed);
        Assert.StartsWith(
            "probe script timed out after 1 s (" + BoundedProcess.TimeoutVariable + ").", timeout.Message);
        Assert.Contains("partial-output-line", timeout.Message);
        Assert.Contains("partial-error-line", timeout.Message);
        Assert.True(
            timeout.Message.Contains("Sent SIGKILL to process group", StringComparison.Ordinal), timeout.Message);
        Assert.True(
            timeout.Message.Contains("Survivors after the kill: none", StringComparison.Ordinal), timeout.Message);
        process.Dispose();
        process.Dispose();
    }

    [Fact]
    public void The_process_leads_its_own_process_group()
    {
        // Field 5 of /proc/<pid>/stat is the process group id; the shell's comm "sh" holds no blank.
        using var process = BoundedProcess.Start(
            Shell("echo \"$$ $(cut -d' ' -f5 /proc/$$/stat)\""), "probe script", "60");

        Assert.True(process.WaitForExit());

        var ids = process.Output.Trim().Split(' ');
        Assert.Equal(2, ids.Length);
        Assert.Equal(ids[0], ids[1]);
    }

    [Fact]
    public void The_group_outlives_its_exited_leader_until_dispose()
    {
        // The command exits at once; the group (its id still in use) is only ended by Dispose.
        var process = BoundedProcess.Start(Shell("exit 0"), "probe script", "60");
        var group = process.GroupId;
        try
        {
            Assert.True(process.WaitForExit());
            Assert.True(GroupMembers(group) > 0, "the group was gone before Dispose, so its id could be reused");
        }
        finally
        {
            process.Dispose();
        }

        Assert.True(Eventually(() => GroupMembers(group) == 0), "Dispose left a member of the group running");
    }

    [Fact]
    public void A_process_that_ends_in_time_returns_its_exit_code_and_output()
    {
        using var process = BoundedProcess.Start(
            Shell("echo out-line; echo err-line >&2; exit 3"), "probe script", "60");

        Assert.True(process.WaitForExit());

        Assert.Equal(3, process.ExitCode);
        Assert.Equal("out-line\nerr-line\n", process.Output);
    }

    private static bool Eventually(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(30)) return false;
            Thread.Sleep(20);
        }
        return true;
    }

    // Live (not zombie) processes whose process group id (field 5 of /proc/<pid>/stat) is the given one.
    private static int GroupMembers(int group)
    {
        var count = 0;
        foreach (var dir in Directory.EnumerateDirectories("/proc"))
        {
            if (!Path.GetFileName(dir).All(char.IsAsciiDigit)) continue;
            try
            {
                var stat = File.ReadAllText(Path.Combine(dir, "stat"));
                var fields = stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
                if (fields[0] != "Z" && fields[2] == group.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    count++;
            }
            catch (IOException)
            {
                // Not a process, or it ended while being read.
            }
        }
        return count;
    }

    private static ProcessStartInfo Shell(string script)
    {
        var start = new ProcessStartInfo("/bin/sh")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(script);
        return start;
    }
}
