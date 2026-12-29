// APIL-228 (probe, never merge): one PASS or FAIL line per case, after the line that says what was seen. A mutant case
// runs the same check against a planted mutant and passes only when the check fails for the stated reason. An observed
// case passes and fails nothing.
#pragma warning disable CA1031 // A case that breaks in any way is a line of the output, and the next case still runs.
sealed class CheckFailed(string message) : Exception(message);

static class Expect
{
    public static int Failed { get; private set; }

    // Set once by Program: whether the server process still accepts a TCP connection.
    public static Func<Task<bool>> ServerUp { get; set; } = () => Task.FromResult(true);

    public static void That(bool holds, string otherwise)
    {
        if (!holds)
        {
            throw new CheckFailed(otherwise);
        }
    }

    public static async Task CaseAsync(string name, Func<CancellationToken, Task<string>> body)
    {
        if (!await ReadyAsync(name))
        {
            return;
        }

        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            Pass(name, await body(limit.Token));
        }
        catch (Exception error)
        {
            Fail(name, Said(error));
        }
    }

    public static async Task MutantAsync(string name, Func<CancellationToken, Task<string>> body,
        Func<string, bool> stated)
    {
        if (!await ReadyAsync(name))
        {
            return;
        }

        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            Fail(name, "the check passed against the mutant: " + await body(limit.Token));
        }
        catch (CheckFailed error)
        {
            if (stated(error.Message) && await ServerUp())
            {
                Pass(name, "the check fails against the mutant: " + error.Message);
            }
            else
            {
                Fail(name, "the check failed, not for the stated reason: " + error.Message);
            }
        }
        catch (Exception error)
        {
            Fail(name, "the case broke before the check: " + Said(error));
        }
    }

    public static async Task ObserveAsync(string name, Func<CancellationToken, Task<string>> body)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            Console.WriteLine($"OBSERVED {name}: {await body(limit.Token)}");
        }
        catch (Exception error)
        {
            Console.WriteLine($"OBSERVED {name}: the check fails: {Said(error)}");
        }
    }

    private static async Task<bool> ReadyAsync(string name)
    {
        if (await ServerUp())
        {
            return true;
        }

        Console.WriteLine($"  {name}: the server process is gone");
        Console.WriteLine($"NOT RUN {name}");
        Failed++;
        return false;
    }

    private static string Said(Exception error) =>
        error is CheckFailed ? error.Message : $"{error.GetType().Name}: {error.Message} {error.InnerException?.Message}";

    private static void Pass(string name, string seen)
    {
        Console.WriteLine($"  {name}: {seen}");
        Console.WriteLine($"PASS {name}");
    }

    private static void Fail(string name, string seen)
    {
        Console.WriteLine($"  {name}: {seen}");
        Console.WriteLine($"FAIL {name}");
        Failed++;
    }
}
