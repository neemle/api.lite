// APIL-227 (probe, never merge): one PASS or FAIL line per case, after the line that says what was seen.
static class Expect
{
    public static int Failed { get; private set; }

    // Set once by Program: whether the server process still accepts a TCP connection.
    public static Func<Task<bool>> ServerUp { get; set; } = () => Task.FromResult(true);

    public static void That(bool holds, string otherwise)
    {
        if (!holds)
        {
            throw new InvalidOperationException(otherwise);
        }
    }

    public static async Task CaseAsync(string name, Func<CancellationToken, Task<string>> body)
    {
        if (!await ServerUp())
        {
            Console.WriteLine($"  {name}: the server process is gone");
            Console.WriteLine($"NOT RUN {name}");
            Failed++;
            return;
        }

        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            var seen = await body(limit.Token);
            Console.WriteLine($"  {name}: {seen}");
            Console.WriteLine($"PASS {name}");
        }
#pragma warning disable CA1031 // A case that breaks in any way is a FAIL line, and the next case still runs.
        catch (Exception error)
#pragma warning restore CA1031
        {
            Console.WriteLine($"  {name}: {error.GetType().Name}: {error.Message} {error.InnerException?.Message}");
            Console.WriteLine($"FAIL {name}");
            Failed++;
        }
    }
}
