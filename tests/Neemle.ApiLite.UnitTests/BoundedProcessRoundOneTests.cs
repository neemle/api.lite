// Provenance: APIL-29 FULL round 1.
using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class BoundedProcessRoundOneTests
{
    [Fact]
    public async Task Unterminated_output_reaches_the_bounded_snapshot()
    {
        using var process = BoundedProcess.Start(
            Shell(
                "head -c 1048576 /dev/zero | tr '\\000' x; " +
                "printf 'tail-marker'; printf 'ready\\n' >&2; exec sleep 120"),
            "unterminated-output probe",
            "30");

        Assert.True(
            await Eventually(() => process.Output.Contains("ready\n")),
            "The script did not finish writing its output.");

        Assert.True(
            await Eventually(() => process.Output.Contains("tail-marker")),
            "Written stdout remains unavailable until newline or EOF.");

        Assert.InRange(process.Output.Length, 0, 18 * 1024);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Exited_parent_does_not_hide_a_running_child(bool timeoutPath)
    {
        using var process = BoundedProcess.Start(
            Shell("sleep 120 & printf 'PIDS:%s:%s\\n' \"$$\" \"$!\""),
            "orphan probe",
            "1");

        const string pattern = @"PIDS:(\d+):(\d+)\n";
        Assert.True(
            await Eventually(() => Regex.IsMatch(process.Output, pattern)),
            "The script did not report its process IDs.");

        var match = Regex.Match(process.Output, pattern);
        var parent = int.Parse(match.Groups[1].Value);
        var child = int.Parse(match.Groups[2].Value);

        try
        {
            Assert.True(
                await Eventually(() => !IsRunning(parent)),
                "The parent did not exit.");

            var diagnostic = "Dispose left the descendant running.";
            if (timeoutPath)
            {
                var timeout = await Task.Run(
                    () => Assert.Throws<SubprocessTimeoutException>(
                        () => process.WaitForExit()))
                    .WaitAsync(TimeSpan.FromSeconds(45));

                diagnostic = timeout.Message;
            }
            else
            {
                process.Dispose();
            }

            Assert.True(
                await Eventually(() => !IsRunning(child), 3),
                diagnostic);
        }
        finally
        {
            // Reclaim only the sleep process created by this test.
            try
            {
                using var survivor = Process.GetProcessById(child);
                survivor.Kill();
                survivor.WaitForExit(5_000);
            }
            catch (ArgumentException)
            {
                // Already reaped.
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }
        }
    }

    private static async Task<bool> Eventually(
        Func<bool> condition, int seconds = 10)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(seconds))
        {
            if (condition()) return true;
            await Task.Delay(20);
        }

        return condition();
    }

    private static bool IsRunning(int pid)
    {
        try
        {
            var stat = File.ReadAllText($"/proc/{pid}/stat");
            var state = stat[stat.LastIndexOf(')') + 2];
            return state is not ('Z' or 'X');
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
    }

    private static ProcessStartInfo Shell(string script)
    {
        var start = new ProcessStartInfo("/bin/sh")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(script);
        return start;
    }
}
