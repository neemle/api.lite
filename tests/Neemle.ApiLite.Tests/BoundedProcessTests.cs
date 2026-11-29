// APIL-29: the deadline harness of the pack-clean tests' nested process. The setting is checked before anything starts,
// a timeout kills the whole tree and fails with the partial output and the tree, and a normal run returns its output.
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
    public void A_timeout_kills_the_whole_tree_and_fails_with_the_partial_output_and_the_tree()
    {
        // The script prints a line, leaves a child holding the output pipe open, and never ends by itself.
        var clock = Stopwatch.StartNew();
        using var process = BoundedProcess.Start(
            Shell("echo partial-output-line; echo partial-error-line >&2; sleep 300 & wait"), "probe script", "1");

        var timeout = Assert.Throws<SubprocessTimeoutException>(() => process.WaitForExit());

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), "the timeout took " + clock.Elapsed);
        Assert.StartsWith(
            "probe script timed out after 1 s (" + BoundedProcess.TimeoutVariable + ").", timeout.Message);
        Assert.Contains("partial-output-line", timeout.Message);
        Assert.Contains("partial-error-line", timeout.Message);
        Assert.Contains("sleep 300", timeout.Message);
        Assert.True(timeout.Message.Contains("Killed the process tree.", StringComparison.Ordinal), timeout.Message);
        Assert.True(
            timeout.Message.Contains("Survivors after the kill: none.", StringComparison.Ordinal), timeout.Message);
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
