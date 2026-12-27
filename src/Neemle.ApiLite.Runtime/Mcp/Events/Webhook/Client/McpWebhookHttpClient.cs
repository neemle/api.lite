using System.Net.Http.Headers;
using System.Net.Security;

namespace Neemle.ApiLite;

/// <summary>
/// The default webhook client: https only, platform certificate trust, no redirects, no cookies, no credentials, no
/// trace context or baggage of the caller's activity, and an attempt that ends after
/// <see cref="McpOptions.WebhookTimeoutMs"/>. It does not check the address it connects to.
/// </summary>
public sealed class McpWebhookHttpClient : IMcpWebhookClient, IDisposable
{
    private const string UserAgent = "api.lite-webhook";
    private static readonly TimeSpan ConnectionLifetime = TimeSpan.FromMinutes(2);

    private readonly McpOptions options;
    private readonly HttpClient http;

    public McpWebhookHttpClient(McpOptions options)
        : this(options, null)
    {
    }

    internal McpWebhookHttpClient(McpOptions options, RemoteCertificateValidationCallback? trust)
    {
        ArgumentNullException.ThrowIfNull(options);
        this.options = options;
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            MaxResponseDrainSize = McpWebhookHandshake.ResponseLimit,
            PooledConnectionLifetime = ConnectionLifetime,
            ActivityHeadersPropagator = null,
        };
        handler.SslOptions.RemoteCertificateValidationCallback = trust;
        http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public async Task<McpWebhookResponse> SendAsync(
        McpWebhookRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Sendable(request)) return McpWebhookResponse.Refused;
        using var message = Message(request);
        using var deadline = new CancellationTokenSource(
            TimeSpan.FromMilliseconds(options.WebhookTimeoutMs), options.TimeProvider);
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, cancellationToken);
        try
        {
            using var answer = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, attempt.Token);
            // Only a 2xx body is read, so that a refusal keeps its status when its body stalls or breaks.
            var body = answer.IsSuccessStatusCode
                ? await ReadAsync(answer.Content, request.ResponseLimit, attempt.Token)
                : ReadOnlyMemory<byte>.Empty;
            return new(McpWebhookOutcome.Answered, (int)answer.StatusCode, body);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(McpWebhookOutcome.Timeout);
        }
        catch (HttpRequestException error)
        {
            return error.HttpRequestError == HttpRequestError.SecureConnectionError
                ? new(McpWebhookOutcome.TlsError)
                : McpWebhookResponse.Refused;
        }
        catch (IOException)
        {
            return McpWebhookResponse.Refused;
        }
    }

    public void Dispose() => http.Dispose();

    // The protocol requires https, and a control character in a header value is never written to the wire.
    private static bool Sendable(McpWebhookRequest request) =>
        request.Url.Scheme == Uri.UriSchemeHttps
        && !request.Headers.Any(header => header.Value.Any(char.IsControl));

    private static HttpRequestMessage Message(McpWebhookRequest request)
    {
        var content = new ReadOnlyMemoryContent(request.Body);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        var message = new HttpRequestMessage(HttpMethod.Post, request.Url) { Content = content };
        message.Headers.Add("User-Agent", UserAgent);
        foreach (var header in request.Headers) message.Headers.Add(header.Key, header.Value);
        return message;
    }

    private static async Task<ReadOnlyMemory<byte>> ReadAsync(HttpContent content, int limit, CancellationToken token)
    {
        if (limit == 0) return ReadOnlyMemory<byte>.Empty;
        var buffer = new byte[limit + 1];
        using var stream = await content.ReadAsStreamAsync(token);
        var read = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, token);
        return buffer.AsMemory(0, read);
    }
}
