using Microsoft.AspNetCore.Http;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-272 QA: the mark ProviderWalk puts after an existing challenge header while it asks a provider never stays on
// the response, however the provider's call ends, and the header is still REST's.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProtocolMarkQaTests
{
    private const string Mark = "apilite-asked";

    private const string Application = "AppScheme realm=\"login\"";

    private const string Own = "Own realm=\"a\"";

    private static readonly TimeSpan Bound = TimeSpan.FromHours(1);

    public static TheoryData<string, string?> Rows
    {
        get
        {
            var rows = new TheoryData<string, string?>();
            foreach (var how in new[]
            {
                "answers", "throws", "faults", "null", "deaf", "aborts", "removes, throws", "assigns, throws",
                "prefixes", "prefixes, throws", "prefixes, deaf", "rewrites",
            })
            {
                rows.Add(how, null);
                rows.Add(how, "c");
            }

            return rows;
        }
    }

    [Theory(DisplayName = "[SEC][APIL-272 QA] no mark on the response, and the header is REST's")]
    [MemberData(nameof(Rows))]
    public async Task No_mark_stays(string how, string? credential)
    {
        var time = new ManualTimeProvider();
        var a = new Writer(how);
        var host = ProtocolAuthHost.Start(
            o =>
            {
                o.Auth.ProviderTimeout = Bound;
                o.Auth.Use(a);
                o.Auth.Use(new HeaderProvider("c"));
            },
            time: time);
        var check = host.On(AuthSurface.Soap);

        DefaultHttpContext Request()
        {
            var abort = new CancellationTokenSource();
            a.Abort = abort;
            return host.Context(context =>
            {
                context.RequestAborted = abort.Token;
                context.Response.Headers.WWWAuthenticate = Application;
                if (credential is not null) context.Request.Headers[HeaderProvider.Header] = credential;
            });
        }

        async Task Finish(Task work)
        {
            if (how.EndsWith("deaf", StringComparison.Ordinal))
            {
                await Settle.Until(() => time.Armed > 0 || work.IsCompleted);
                time.Advance(Bound);
            }

            await work;
        }

        var rest = Request();
        await Finish(host.RestAsync("a", rest));
        var expected = rest.Response.Headers.WWWAuthenticate.ToString();

        var context = Request();
        var first = check.CheckAsync(context, ["a", "c"]);
        await Finish(first);
        var refusal = await first;
        var header = context.Response.Headers.WWWAuthenticate.ToString();

        Assert.DoesNotContain(Mark, header, StringComparison.Ordinal);
        if (refusal is not null)
        {
            Assert.Equal(expected, header);
            return;
        }

        Assert.Equal(Application, header);
        Assert.NotNull(await check.RequireAsync(context, "a"));
        var known = context.Response.Headers.WWWAuthenticate.ToString();
        Assert.DoesNotContain(Mark, known, StringComparison.Ordinal);
        Assert.Equal(expected, known);
    }

    private sealed class Writer(string how) : IAuthenticationProvider
    {
        internal CancellationTokenSource? Abort { get; set; }

        public string Name => "a";

        public AuthSchemeDescriptor Descriptor { get; } = new("a", OpenApiSecuritySchemeObject.Http("bearer"));

        public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken)
        {
            var headers = context.Response.Headers;
            if (how.StartsWith("removes", StringComparison.Ordinal))
            {
                headers.Remove("WWW-Authenticate");
            }
            else if (how.StartsWith("assigns", StringComparison.Ordinal))
            {
                headers.WWWAuthenticate = Own;
            }
            else if (how.StartsWith("prefixes", StringComparison.Ordinal))
            {
                headers.WWWAuthenticate = Own + ", " + headers.WWWAuthenticate.ToString();
            }
            else if (how == "rewrites")
            {
                headers.WWWAuthenticate = headers.WWWAuthenticate.ToString() + ", " + Own;
            }
            else
            {
                headers.Append("WWW-Authenticate", Own);
            }

            if (how.EndsWith("throws", StringComparison.Ordinal)) throw new InvalidOperationException("scripted");
            if (how.EndsWith("deaf", StringComparison.Ordinal))
            {
                return new TaskCompletionSource<AuthResult>().Task;
            }

            if (how == "faults") return Task.FromException<AuthResult>(new InvalidOperationException("scripted"));
            if (how == "null") return Task.FromResult<AuthResult>(null!);
            if (how == "aborts") Abort!.Cancel();
            return Task.FromResult(AuthResult.Anonymous());
        }
    }
}
