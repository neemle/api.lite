// APIL-227 (probe, never merge): the actions behind the socket. "slow" honours its token, "stubborn" ignores it.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;

static class Actions
{
    private static readonly ConcurrentDictionary<string, string> Outcomes = new();

    public static async Task<string> RunAsync(string message, HttpContext context, CancellationToken token)
    {
        var words = message.Split(' ', 3);
        return words[0] switch
        {
            "who" => $"{context.Request.Protocol} {context.Request.Method}",
            "slow" => await SlowAsync(Milliseconds(words[1]), words[2], token),
            "stubborn" => await StubbornAsync(Milliseconds(words[1]), words[2], token),
            "outcome" => Outcomes.GetValueOrDefault(words[1], "none"),
            "crypto" => await ChildAsync(words[1], token),
            _ => message,
        };
    }

    private static async Task<string> ChildAsync(string algorithm, CancellationToken token)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        start.ArgumentList.Add("crypto");
        start.ArgumentList.Add(algorithm);
        using var child = Process.Start(start)!;
        var error = child.StandardError.ReadToEndAsync(token);
        var output = child.StandardOutput.ReadToEndAsync(token);
        await child.WaitForExitAsync(token);
        return $"exit {child.ExitCode}: {(await error).Trim()} {(await output).Trim()}";
    }

    private static int Milliseconds(string word) => int.Parse(word, CultureInfo.InvariantCulture);

    private static async Task<string> SlowAsync(int milliseconds, string id, CancellationToken token)
    {
        Outcomes[id] = "running";
        try
        {
            await Task.Delay(milliseconds, token);
            Record(id, "completed");
        }
        catch (OperationCanceledException)
        {
            Record(id, "cancelled");
        }

        return $"done {id}";
    }

    private static async Task<string> StubbornAsync(int milliseconds, string id, CancellationToken token)
    {
        Outcomes[id] = "running";
        await Task.Delay(milliseconds, CancellationToken.None);
        Record(id, token.IsCancellationRequested ? "completed after the token fired" : "completed");
        return $"done {id}";
    }

    private static void Record(string id, string outcome)
    {
        Outcomes[id] = outcome;
        Console.WriteLine($"probe: action {id} {outcome}");
    }
}
