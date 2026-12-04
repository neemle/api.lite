// APIL-29: a nested process a test starts (the pack-clean tests' `dotnet msbuild`) gets one honest deadline.
// - The deadline is APILITE_TEST_SUBPROCESS_TIMEOUT_SECONDS, a whole number of seconds from 1 to 900 (default 180),
//   checked before the process starts.
// - The process runs in its own process group (started through setsid), so it and every descendant that stays in the
//   group, also one left behind after the process itself exited, are killed together. A sentinel member keeps the
//   group id in use until teardown (ProcessGroup). A descendant that leaves the group (setsid, setpgid) is out of
//   scope: full containment would need a cgroup or a container of its own.
// - Both streams are read in fixed-size chunks into bounded stores (BoundedOutput).
// - The process is done when it has exited and both streams have ended. Otherwise, at the deadline, the group is
//   killed and given a bounded wait to be empty, and SubprocessTimeoutException reports the group, the partial output
//   and whether anything survived. That timeout is always the failure; nothing after it may replace it. No retry.
// Linux only (setsid and kill on a group), which is where the stages run the tests.
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Neemle.ApiLite.Tests;

internal sealed class BoundedProcess : IDisposable
{
    internal const string TimeoutVariable = "APILITE_TEST_SUBPROCESS_TIMEOUT_SECONDS";
    internal const int DefaultTimeoutSeconds = 180;
    internal const int MinTimeoutSeconds = 1;
    internal const int MaxTimeoutSeconds = 900;
    private static readonly TimeSpan AfterKillWait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan GroupFormWait = TimeSpan.FromSeconds(10);

    private readonly Process process;
    private readonly ProcessGroup group;
    private readonly BoundedOutput stdout;
    private readonly BoundedOutput stderr;
    private readonly string what;
    private readonly int timeoutSeconds;
    private readonly string timeoutSource;
    private int disposed;
    private bool groupFormed;
    private readonly Func<int, bool>? groupExists;

    private BoundedProcess(
        Process process, string what, int timeoutSeconds, string timeoutSource, Func<int, bool>? groupExists)
    {
        this.process = process;
        this.groupExists = groupExists;
        this.what = what;
        this.timeoutSeconds = timeoutSeconds;
        this.timeoutSource = timeoutSource;
        group = new ProcessGroup(process.Id);
        stdout = BoundedOutput.Read(process.StandardOutput.BaseStream);
        stderr = BoundedOutput.Read(process.StandardError.BaseStream);
    }

    /// <summary>The deadline from APILITE_TEST_SUBPROCESS_TIMEOUT_SECONDS; unset or empty means the default.</summary>
    internal static int TimeoutSeconds(string? setting)
    {
        if (string.IsNullOrEmpty(setting)) return DefaultTimeoutSeconds;
        // Digits only: no sign, no blanks, no decimal point; a value too large for an int fails the parse.
        if (!int.TryParse(setting, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || seconds < MinTimeoutSeconds || seconds > MaxTimeoutSeconds)
            throw new InvalidOperationException(
                $"{TimeoutVariable}='{setting}' is not a whole number of seconds from {MinTimeoutSeconds} to "
                + $"{MaxTimeoutSeconds}; unset it for the default of {DefaultTimeoutSeconds}.");
        return seconds;
    }

    /// <summary>Starts the process with the deadline from the environment; an invalid setting fails first.</summary>
    internal static BoundedProcess Start(ProcessStartInfo start, string what) =>
        Start(start, what, Environment.GetEnvironmentVariable(TimeoutVariable));

    internal static BoundedProcess Start(ProcessStartInfo start, string what, string? setting) =>
        Start(start, what, setting, null);

    // groupExists is a test's own answer to "has the group formed" in place of the real probe of the group.
    internal static BoundedProcess Start(
        ProcessStartInfo start, string what, string? setting, Func<int, bool>? groupExists)
    {
        var seconds = TimeoutSeconds(setting);
        var process = Process.Start(InOwnGroup(start))
            ?? throw new InvalidOperationException(what + ": the process did not start.");
        // The id is read before Dispose: a disposed Process has none, and asking for it would raise another
        // exception in place of the one that says the group did not form.
        var id = process.Id;
        var bounded = new BoundedProcess(
            process, what, seconds, string.IsNullOrEmpty(setting) ? "default" : TimeoutVariable, groupExists);
        if (bounded.WaitGroupFormed()) return bounded;
        bounded.Dispose();
        throw new InvalidOperationException($"{what}: setsid did not form process group {id} in time.");
    }

    // The group exists once setsid has run in the new process, and its sentinel keeps it until teardown; a group
    // that was never seen is never signalled.
    private bool WaitGroupFormed()
    {
        var clock = Stopwatch.StartNew();
        while (!(groupFormed = GroupExists()))
        {
            if (process.HasExited || clock.Elapsed >= GroupFormWait) return groupFormed = GroupExists();
            Thread.Sleep(10);
        }
        return true;
    }

    private bool GroupExists() => groupExists?.Invoke(group.Id) ?? group.Exists();

    public int ExitCode => process.ExitCode;

    /// <summary>The id of the process group the process leads.</summary>
    internal int GroupId => group.Id;

    /// <summary>Standard output then standard error, as read so far.</summary>
    public string Output => stdout.Snapshot() + stderr.Snapshot();

    /// <summary>True when the process exited and both streams ended within the deadline; otherwise throws.</summary>
    public bool WaitForExit()
    {
        var done = Task.WhenAll(process.WaitForExitAsync(), stdout.Drained, stderr.Drained);
        if (done.Wait(TimeSpan.FromSeconds(timeoutSeconds))) return true;
        throw Timeout();
    }

    // Every step reports into the message and none may throw past it: the timeout stays the failure.
    private SubprocessTimeoutException Timeout()
    {
        var report = new StringBuilder($"{what} timed out after {timeoutSeconds} s ({timeoutSource}).\n");
        report.AppendLine(Step(() => $"Process {process.Id} (group {group.Id}) "
            + (process.HasExited ? "had exited; something in its group still held its output." : "was running.")));
        report.AppendLine(Step(() => groupFormed ? group.Kill() : "The process group was never formed."));
        report.AppendLine(Step(() => group.WaitEmpty(AfterKillWait)
            ? $"Survivors after the kill: none (process group {group.Id} is empty)."
            : $"Survivors after the kill: process group {group.Id} still has processes "
              + $"{AfterKillWait.TotalSeconds:0} s later."));
        report.AppendLine("Standard output so far:").AppendLine(Shown(stdout.Snapshot()));
        report.AppendLine("Standard error so far:").AppendLine(Shown(stderr.Snapshot()));
        return new SubprocessTimeoutException(report.ToString());
    }

    private static string Step(Func<string> step)
    {
        try
        {
            return step();
        }
        catch (Exception e)
        {
            return $"({e.GetType().Name}: {e.Message})";
        }
    }

    private static string Shown(string text) => text.Length == 0 ? "  (none)" : text;

    /// <summary>
    /// Kills whatever is left of the group and the process itself, and returns once the group is gone (within a
    /// bound), so nothing killed here is still being torn down afterwards. Idempotent, and never throws.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        if (groupFormed)
        {
            Step(group.Kill);
            Step(() =>
            {
                group.WaitEmpty(AfterKillWait);
                return "";
            });
        }
        Step(() =>
        {
            // The process is this host's child, so its pid cannot belong to anyone else until it is reaped.
            if (!process.HasExited) process.Kill();
            process.Dispose();
            return "";
        });
    }

    // The same command, run through setsid: the process becomes the leader of a new session and process group whose
    // id is its own pid (a child of this test host is never a group leader, so setsid execs in place). A shell starts
    // the sentinel, a sleep with its streams closed so it holds no pipe, and then becomes the command.
    private const string Sentinel = "sleep 86400 </dev/null >/dev/null 2>&1 & exec \"$@\"";

    private static ProcessStartInfo InOwnGroup(ProcessStartInfo start)
    {
        if (start.UseShellExecute || !string.IsNullOrEmpty(start.Arguments))
            throw new InvalidOperationException("BoundedProcess takes a command with ArgumentList and no shell.");
        var grouped = new ProcessStartInfo("setsid")
        {
            WorkingDirectory = start.WorkingDirectory,
            UseShellExecute = false,
            RedirectStandardInput = start.RedirectStandardInput,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[] { "/bin/sh", "-c", Sentinel, "bounded-process", start.FileName })
            grouped.ArgumentList.Add(argument);
        foreach (var argument in start.ArgumentList) grouped.ArgumentList.Add(argument);
        foreach (var (name, value) in start.Environment) grouped.Environment[name] = value;
        return grouped;
    }
}
