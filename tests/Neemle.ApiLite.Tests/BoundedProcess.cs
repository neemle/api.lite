// APIL-29: a nested process a test starts (the pack-clean tests' `dotnet msbuild`) runs under one deadline, set by
// APILITE_TEST_SUBPROCESS_TIMEOUT_SECONDS (a whole number of seconds from 1 to 900, default 180) and checked before
// the process starts. Its output is read as it arrives into bounded buffers, so nothing waits for the end of a stream
// that a hung process keeps open. On a timeout the process tree is described, killed (entire tree) and waited for
// within a bound, and the test fails with SubprocessTimeoutException carrying the partial output, the tree and any
// survivor; the timeout is the failure even when describing or killing the tree throws. There is no retry.
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Neemle.ApiLite.Tests;

internal sealed class SubprocessTimeoutException(string message) : Exception(message);

internal sealed class BoundedProcess : IDisposable
{
    internal const string TimeoutVariable = "APILITE_TEST_SUBPROCESS_TIMEOUT_SECONDS";
    internal const int DefaultTimeoutSeconds = 180;
    internal const int MinTimeoutSeconds = 1;
    internal const int MaxTimeoutSeconds = 900;

    // Output kept per stream (the most recent characters), processes described, and the waits after a kill or an exit.
    private const int KeptCharacters = 16 * 1024;
    private const int DescribedProcesses = 64;
    private const int DescribedCommandLine = 400;
    private static readonly TimeSpan AfterKillWait = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan OutputCloseWait = TimeSpan.FromSeconds(15);

    private readonly Process process;
    private readonly string what;
    private readonly int timeoutSeconds;
    private readonly string timeoutSource;
    private readonly BoundedText stdout = new();
    private readonly BoundedText stderr = new();

    private BoundedProcess(Process process, string what, int timeoutSeconds, string timeoutSource)
    {
        this.process = process;
        this.what = what;
        this.timeoutSeconds = timeoutSeconds;
        this.timeoutSource = timeoutSource;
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

    internal static BoundedProcess Start(ProcessStartInfo start, string what, string? setting)
    {
        var seconds = TimeoutSeconds(setting);
        if (!start.RedirectStandardOutput || !start.RedirectStandardError || start.UseShellExecute)
            throw new InvalidOperationException(what + ": BoundedProcess needs both streams redirected.");

        var process = new Process { StartInfo = start };
        var bounded = new BoundedProcess(
            process, what, seconds, string.IsNullOrEmpty(setting) ? "default" : TimeoutVariable);
        process.OutputDataReceived += (_, e) => bounded.stdout.Add(e.Data);
        process.ErrorDataReceived += (_, e) => bounded.stderr.Add(e.Data);
        try
        {
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
        catch
        {
            bounded.Dispose();
            throw;
        }
        return bounded;
    }

    public int ExitCode => process.ExitCode;

    /// <summary>Standard output then standard error, as read so far.</summary>
    public string Output => stdout.Snapshot() + stderr.Snapshot();

    /// <summary>
    /// True once the process has exited and both its streams have closed. On the deadline, or when the process exits
    /// but a stream stays open past a bound, the tree is killed and SubprocessTimeoutException is thrown.
    /// </summary>
    public bool WaitForExit()
    {
        if (!process.WaitForExit(TimeSpan.FromSeconds(timeoutSeconds)))
            throw Fail($"{what} timed out after {timeoutSeconds} s ({timeoutSource}).");
        // WaitForExit(TimeSpan) does not wait for the redirected streams; their end is awaited within a bound, so a
        // descendant that keeps a pipe open cannot block the test.
        if (!stdout.WaitClosed(OutputCloseWait) || !stderr.WaitClosed(OutputCloseWait))
            throw Fail($"{what} exited, but its output stayed open for {OutputCloseWait.TotalSeconds:0} s more.");
        return true;
    }

    // Describes the tree, kills it in a finally, waits for it within a bound, and builds the failure. Nothing here may
    // replace the timeout with another exception: each step's error is reported in the message instead.
    private SubprocessTimeoutException Fail(string headline)
    {
        var report = new StringBuilder(headline).AppendLine();
        IReadOnlyList<ProcessInfo> tree = [];
        try
        {
            try
            {
                tree = ProcessTree(process.Id);
                report.AppendLine("Process tree before the kill (pid, parent, command line):");
                foreach (var p in tree) report.AppendLine($"  {p}");
                if (tree.Count == 0) report.AppendLine("  (not available on this system)");
            }
            catch (Exception e)
            {
                report.AppendLine("Describing the process tree failed: " + e.Message);
            }
        }
        finally
        {
            try
            {
                process.Kill(entireProcessTree: true);
                report.AppendLine(process.WaitForExit(AfterKillWait)
                    ? "Killed the process tree."
                    : $"Killed the process tree; the process had not exited {AfterKillWait.TotalSeconds:0} s later.");
            }
            catch (Exception e)
            {
                report.AppendLine("Killing the process tree failed: " + e.Message);
            }
        }

        try
        {
            // A kill is delivered asynchronously: a descendant can still run for a moment after the root has exited,
            // so the whole tree is given the same bound to go before anything left is reported as a survivor.
            var bound = Stopwatch.StartNew();
            var survivors = tree.Where(p => p.IsAlive()).ToList();
            while (survivors.Count > 0 && bound.Elapsed < AfterKillWait)
            {
                Thread.Sleep(100);
                survivors = survivors.Where(p => p.IsAlive()).ToList();
            }
            report.AppendLine(survivors.Count == 0
                ? "Survivors after the kill: none."
                : "Survivors after the kill: " + string.Join("; ", survivors));
        }
        catch (Exception e)
        {
            report.AppendLine("Checking for survivors failed: " + e.Message);
        }

        report.AppendLine("Standard output so far:").AppendLine(Shown(stdout.Snapshot()));
        report.AppendLine("Standard error so far:").AppendLine(Shown(stderr.Snapshot()));
        return new SubprocessTimeoutException(report.ToString());
    }

    private static string Shown(string text) => text.Length == 0 ? "  (none)" : text;

    public void Dispose()
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Never started, or already gone.
        }
        process.Dispose();
    }

    // The process and its descendants from /proc (Linux, where the stages run); empty where /proc does not exist.
    private static IReadOnlyList<ProcessInfo> ProcessTree(int root)
    {
        if (!Directory.Exists("/proc")) return [];
        var all = new List<ProcessInfo>();
        foreach (var dir in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(dir), NumberStyles.None, CultureInfo.InvariantCulture, out var pid))
                continue;
            if (ProcessInfo.Read(pid) is { } info) all.Add(info);
        }
        // Breadth first from the root, parents before their children.
        var tree = all.Where(p => p.Pid == root).ToList();
        for (var i = 0; i < tree.Count && tree.Count < DescribedProcesses; i++)
        {
            var parent = tree[i].Pid;
            tree.AddRange(all.Where(p => p.Parent == parent).Take(DescribedProcesses - tree.Count).ToList());
        }
        return tree;
    }

    private sealed record ProcessInfo(int Pid, int Parent, string StartTicks, string CommandLine)
    {
        public static ProcessInfo? Read(int pid)
        {
            try
            {
                // /proc/<pid>/stat: "pid (comm) state ppid ... starttime(22nd field) ..."; comm may hold spaces.
                var stat = File.ReadAllText($"/proc/{pid}/stat");
                var fields = stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
                var parent = int.Parse(fields[1], CultureInfo.InvariantCulture);
                var start = fields[19];
                var command = File.ReadAllText($"/proc/{pid}/cmdline").Replace('\0', ' ').Trim();
                if (command.Length > DescribedCommandLine) command = command[..DescribedCommandLine] + "...";
                return new ProcessInfo(pid, parent, start, command);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException
                                          or IndexOutOfRangeException or ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        // The same process still runs: the pid exists and started at the same moment (a reused pid does not count).
        public bool IsAlive() => Read(Pid) is { } now && now.StartTicks == StartTicks && !IsZombie(Pid);

        private static bool IsZombie(int pid)
        {
            try
            {
                var stat = File.ReadAllText($"/proc/{pid}/stat");
                return stat[stat.LastIndexOf(')')..].StartsWith(") Z", StringComparison.Ordinal);
            }
            catch (IOException)
            {
                return false;
            }
        }

        public override string ToString() => $"{Pid}, {Parent}, {CommandLine}";
    }

    // The most recent KeptCharacters of one stream, safe to read while lines still arrive; Add(null) marks its end.
    private sealed class BoundedText
    {
        private readonly object gate = new();
        private readonly StringBuilder text = new();
        private readonly ManualResetEventSlim closed = new();
        private long dropped;

        public void Add(string? line)
        {
            if (line is null)
            {
                closed.Set();
                return;
            }
            lock (gate)
            {
                text.Append(line).Append('\n');
                if (text.Length > KeptCharacters)
                {
                    var excess = text.Length - KeptCharacters;
                    text.Remove(0, excess);
                    dropped += excess;
                }
            }
        }

        public bool WaitClosed(TimeSpan bound) => closed.Wait(bound);

        public string Snapshot()
        {
            lock (gate)
                return dropped == 0 ? text.ToString() : $"[... {dropped} earlier characters dropped]\n{text}";
        }
    }
}
