using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-146 AC8, AC4 (grep) and AC12 (vocabulary): ApiHelpers.Unauthorized() is the one writer of a 401, it reads the
// stashed challenge when it executes, and nothing a provider or a request carried reaches the answer.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ChainSingleWriterTests
{
    private const string Credential = "SENTINEL-CREDENTIAL-8d41";
    private static readonly string Forbidden = "ten" + "ant";
    private const string ExceptionText = "SENTINEL-EXCEPTION-5c07";

    private static async Task<(DefaultHttpContext Context, string Body)> Execute(Action<HttpContext>? prepare = null, int times = 1)
    {
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
        context.Response.Body = new MemoryStream();
        prepare?.Invoke(context);
        for (var i = 0; i < times; i++) await ApiHelpers.Unauthorized().ExecuteAsync(context);
        return (context, Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray()));
    }

    [Fact(DisplayName = "[SEC][UC-033] [APIL-146 AC8] with no challenge stashed the 401 is today's bytes and carries no WWW-Authenticate")]
    public async Task No_challenge_is_todays_bytes()
    {
        var (context, body) = await Execute();

        Assert.Equal(401, context.Response.StatusCode);
        Assert.StartsWith("application/json", context.Response.ContentType, StringComparison.Ordinal);
        Assert.Equal("{\"error\":\"Unauthorized\"}", body);
        Assert.False(context.Response.Headers.ContainsKey("WWW-Authenticate"));
        Assert.Equal(401, Assert.IsAssignableFrom<IStatusCodeHttpResult>(ApiHelpers.Unauthorized()).StatusCode);
        Assert.Equal("application/json", Assert.IsAssignableFrom<IContentTypeHttpResult>(ApiHelpers.Unauthorized()).ContentType);
    }

    [Theory(DisplayName = "[SEC][UC-033] [APIL-146 AC8] a stashed Failed or Anonymous outcome adds no challenge; a stashed Challenge adds the rendered header exactly once, however often the answer executes")]
    [InlineData("failed", null, 1)]
    [InlineData("anonymous", null, 1)]
    [InlineData("challenge", "Bearer realm=\"chain\", error=\"invalid_token\"", 1)]
    [InlineData("challenge", "Bearer realm=\"chain\", error=\"invalid_token\"", 2)]
    public async Task The_stashed_challenge_is_written_once(string kind, string? header, int times)
    {
        var (context, body) = await Execute(c => ChainStash.Write(c, kind switch
        {
            "failed" => ChainOutcome.Failed,
            "anonymous" => ChainOutcome.Anonymous,
            _ => ChainOutcome.Challenged(ChainHost.Bearer("invalid_token")),
        }), times);

        Assert.Equal(401, context.Response.StatusCode);
        Assert.Equal(header is null ? [] : new[] { header }, context.Response.Headers.WWWAuthenticate.ToArray());
        Assert.StartsWith("{\"error\":\"Unauthorized\"}", body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-033] [APIL-146 AC8] the presented credential and a provider's exception text appear in no 401 body, no header, no Items key or value and no log line")]
    public async Task Nothing_a_provider_or_a_request_carried_is_kept_or_written()
    {
        var log = new Capture();
        var host = ChainHost.Start(
            o => o.Auth.Rest.Use(new FakeAuthenticationProvider("a", FakeAuthStep.Throw(new InvalidOperationException(ExceptionText)))),
            mcp: false, configureServices: s => s.AddLogging(b => b.AddProvider(log)));

        var reply = await host.Send(ChainHost.ProtectedPath, prepare: c => c.Request.Headers.Authorization = "Bearer " + Credential);

        var seen = new StringBuilder(reply.Body);
        foreach (var header in reply.Context.Response.Headers) seen.Append(header.Key).Append(header.Value);
        foreach (var item in reply.Context.Items) seen.Append(item.Key).Append(item.Value);
        seen.Append(log.Text);
        Assert.Equal(401, reply.Status);
        Assert.Single(reply.Context.Items);
        Assert.DoesNotContain(Credential, seen.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(ExceptionText, seen.ToString(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-033] [APIL-146 AC8] no source line of the runtime emits a 401 outside ApiHelpers")]
    public void Only_ApiHelpers_writes_a_401()
    {
        var offenders = Runtime()
            .Where(f => Path.GetFileName(f) != "ApiHelpers.cs")
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (File: f, Line: i + 1, Text: line.Trim())))
            .Where(l => !l.Text.StartsWith("//", StringComparison.Ordinal) && Regex.IsMatch(l.Text, @"Status401|\b401\b"))
            .Select(l => $"{Path.GetFileName(l.File)}:{l.Line}")
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact(DisplayName = "[APIL-146 AC4] the files of the leaf hold no .Result, GetAwaiter().GetResult() and .Wait(")]
    public void No_blocking_wait_in_the_leaf()
    {
        var offenders = Runtime()
            .Where(f => f.Contains("Auth/Chain/", StringComparison.Ordinal)
                || Path.GetFileName(f) is "ApiLiteExtensions.cs" or "ApiHelpers.cs" or "McpEndpoint.cs" or "AuthStartup.cs")
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"\.Result\b|GetAwaiter\(\)\s*\.GetResult\(\)|\.Wait\("))
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact(DisplayName = "[APIL-146 AC12] the files of the chain tree use none of the vocabulary the leaf forbids")]
    public void No_forbidden_word_in_the_chain_files()
    {
        var chain = Runtime().Where(f => f.Contains("Auth/Chain/", StringComparison.Ordinal)).ToArray();

        Assert.NotEmpty(chain);
        Assert.DoesNotContain(chain, f => File.ReadAllText(f).Contains(Forbidden, StringComparison.OrdinalIgnoreCase));
    }

    private static string[] Runtime() =>
        [.. Directory.EnumerateFiles(Path.Combine(LibraryTree.Root, "src", "Neemle.ApiLite.Runtime"), "*.cs", SearchOption.AllDirectories)
            .Select(f => f.Replace('\\', '/'))
            .Where(f => !f.Contains("/obj/", StringComparison.Ordinal) && !f.Contains("/bin/", StringComparison.Ordinal))];

    private sealed class Capture : ILoggerProvider
    {
        private readonly StringBuilder text = new();

        internal string Text
        {
            get
            {
                lock (text) return text.ToString();
            }
        }

        public ILogger CreateLogger(string categoryName) => new Sink(this);

        public void Dispose()
        {
        }

        private sealed class Sink(Capture owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (owner.text) owner.text.AppendLine(formatter(state, exception) + exception);
            }
        }
    }
}
