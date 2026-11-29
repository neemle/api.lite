// Provenance: APIL-29 FULL round 2.
using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class BoundedProcessRoundTwoTests
{
    [Fact]
    public async Task End_of_stream_flushes_an_incomplete_utf8_sequence()
    {
        using var stream = new MemoryStream(
            new byte[] { (byte)'x', 0xE2, 0x82 });
        var output = BoundedOutput.Read(stream);

        await output.Drained.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal("x\uFFFD", output.Snapshot());
    }

    private static async Task<int> DetachedPid(BoundedProcess process)
    {
        var pid = 0;
        Assert.True(
            await Eventually(() =>
            {
                var match = Regex.Match(
                    process.Output, @"DETACHED:(\d+)\n");
                if (!match.Success) return false;
                pid = int.Parse(match.Groups[1].Value);
                return true;
            }, 30),
            "The descendant did not report readiness after setsid.");
        return pid;
    }

    private static async Task<bool> Eventually(
        Func<bool> condition, int seconds)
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

    private static void Reclaim(int pid)
    {
        try
        {
            using var child = Process.GetProcessById(pid);
            if (!child.HasExited) child.Kill();
            child.WaitForExit(5_000);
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
