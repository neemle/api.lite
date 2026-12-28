// APIL-224: calls the trivial server, one PASS or FAIL line per case; the exit code is 0 only when every case passed.
var host = Environment.GetEnvironmentVariable("SERVER_HOST") ?? "server";
using var http = new HttpClient { BaseAddress = new Uri($"http://{host}:8080"), Timeout = TimeSpan.FromSeconds(10) };

var failed = 0;
await Case("ping", "/ping", 200, "pong");
await Case("unknown-route", "/nothing", 404, "");
return failed == 0 ? 0 : 1;

async Task Case(string name, string path, int status, string body)
{
    try
    {
        using var response = await http.GetAsync(path);
        var text = await response.Content.ReadAsStringAsync();
        if ((int)response.StatusCode == status && text == body)
        {
            Console.WriteLine($"PASS {name}");
            return;
        }

        Console.WriteLine($"FAIL {name}");
        Console.WriteLine($"  GET {path}: expected {status} '{body}', got {(int)response.StatusCode} '{text}'");
    }
    catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
    {
        Console.WriteLine($"FAIL {name}");
        Console.WriteLine($"  GET {path}: {error.Message}");
    }

    failed++;
}
