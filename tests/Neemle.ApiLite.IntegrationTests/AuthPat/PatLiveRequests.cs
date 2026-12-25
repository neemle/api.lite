using System.Net;
using System.Text;
using static Neemle.ApiLite.Tests.PatLiveHost;

namespace Neemle.ApiLite.Tests;

internal static class PatLiveRequests
{
    internal static HttpRequestMessage Request(
        bool mcp, string query = "", string? authorization = null, string header = "Authorization")
    {
        var request = mcp
            ? new HttpRequestMessage(HttpMethod.Post, "/mcp" + query)
            {
                Content = new StringContent(Initialize, Encoding.UTF8, "application/json"),
            }
            : new HttpRequestMessage(HttpMethod.Get, ProtectedPath + query);
        if (authorization is not null)
        {
            request.Headers.TryAddWithoutValidation(header, authorization);
        }

        return request;
    }

    internal static async Task<(HttpStatusCode Status, string Body)> Send(PatLiveHost live, HttpRequestMessage request)
    {
        using var message = request;
        using var response = await live.Client.SendAsync(message);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }
}
