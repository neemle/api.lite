using System.Diagnostics;
using System.Text;

namespace PackCheck;

internal static class ProcessRunner
{
    internal const int DeadlineExit = -9999;

    internal static (int Exit, string Output) Dotnet(
        string dir, string[] arguments, params (string Key, string Value)[] environment) =>
        Dotnet(dir, arguments, null, environment);

    // With a deadline, a process (or an output pipe a child keeps open) still running at its end is killed with its
    // children; the answer is DeadlineExit and the output written so far.
    internal static (int Exit, string Output) Dotnet(
        string dir, string[] arguments, TimeSpan? deadline, params (string Key, string Value)[] environment)
    {
        var psi = new ProcessStartInfo("dotnet") { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in arguments) psi.ArgumentList.Add(a);
        foreach (var (key, value) in environment) psi.Environment[key] = value;
        psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        var output = new StringBuilder();
        var ended = new[] { new TaskCompletionSource(), new TaskCompletionSource() };
        using var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => Collect(output, ended[0], e);
        p.ErrorDataReceived += (_, e) => Collect(output, ended[1], e);
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        var limit = deadline ?? Timeout.InfiniteTimeSpan;
        var clock = Stopwatch.StartNew();
        var streams = new Task[] { ended[0].Task, ended[1].Task };
        if (p.WaitForExit(limit) && Task.WaitAll(streams, Remaining(limit, clock)))
            return (p.ExitCode, Written(output));
        if (!p.HasExited) p.Kill(entireProcessTree: true);
        Task.WaitAll(streams, TimeSpan.FromSeconds(10));
        return (DeadlineExit, Written(output));
    }

    private static TimeSpan Remaining(TimeSpan limit, Stopwatch clock) =>
        limit == Timeout.InfiniteTimeSpan ? limit : TimeSpan.FromTicks(Math.Max(0, (limit - clock.Elapsed).Ticks));

    // A line of either stream joins the one output; the end of a stream (null data) is noted.
    private static void Collect(StringBuilder output, TaskCompletionSource ended, DataReceivedEventArgs e)
    {
        if (e.Data is null) { ended.TrySetResult(); return; }
        lock (output) output.AppendLine(e.Data);
    }

    private static string Written(StringBuilder output)
    {
        lock (output) return output.ToString();
    }
}
