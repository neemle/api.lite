// What this file shows
//   The container health probe (docker/demo/Dockerfile). The production image has no shell and no curl, so the
//   HEALTHCHECK runs the demo itself with --health: it asks the server of its own container for the OpenAPI document
//   and answers with its exit code, 0 when the server answered 200 and 1 otherwise. The address is the one the server
//   listens on (ASPNETCORE_URLS), with a wildcard host read as the loopback of the same container.

namespace ApiLiteDemo;

internal static class HealthProbe
{
    public const string DefaultUrl = "http://127.0.0.1:5088";

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(3);

    private static readonly string[] Wildcards = ["://+:", "://*:", "://0.0.0.0:", "://[::]:"];

    public static Uri Target(string? urls)
    {
        var first = (string.IsNullOrWhiteSpace(urls) ? DefaultUrl : urls).Split(';')[0].Trim();
        foreach (var wildcard in Wildcards)
            first = first.Replace(wildcard, "://127.0.0.1:", StringComparison.Ordinal);
        return new UriBuilder(new Uri(first)) { Path = "/openapi.json" }.Uri;
    }

    public static async Task<int> RunAsync(string? urls)
    {
        try
        {
            using var client = new HttpClient { Timeout = Deadline };
            using var response = await client.GetAsync(Target(urls));
            return response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or UriFormatException)
        {
            return 1;
        }
    }
}
