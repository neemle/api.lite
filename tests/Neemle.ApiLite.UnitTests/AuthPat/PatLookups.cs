using System.Security.Cryptography;
using System.Text;

namespace Neemle.ApiLite.Tests;

internal sealed class PatLookups
{
    private readonly Func<string, CancellationToken, ValueTask<PatIdentity?>> answer;
    private readonly List<string> tokens = [];
    private readonly object gate = new();

    private PatLookups(Func<string, CancellationToken, ValueTask<PatIdentity?>> answer) => this.answer = answer;

    internal int Calls
    {
        get
        {
            lock (gate)
            {
                return tokens.Count;
            }
        }
    }

    internal IReadOnlyList<string> Tokens
    {
        get
        {
            lock (gate)
            {
                return [.. tokens];
            }
        }
    }

    internal Func<string, CancellationToken, ValueTask<PatIdentity?>> Ask => Run;

    internal static string IdOf(string token) =>
        "tid-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)))[..12];

    internal static PatIdentity Identity(string token, string subject = PatKit.Subject) =>
        new(subject, IdOf(token)) { Scopes = ["read", "write"] };

    internal static PatLookups Accepting() => new((token, _) => ValueTask.FromResult<PatIdentity?>(Identity(token)));

    internal static PatLookups Only(string valid) => new((token, _) =>
        ValueTask.FromResult(token == valid ? Identity(token) : null));

    internal static PatLookups Unknown() => new((_, _) => ValueTask.FromResult<PatIdentity?>(null));

    internal static PatLookups Returning(Func<string, PatIdentity?> make) => new((token, _) =>
        ValueTask.FromResult(make(token)));

    internal static PatLookups Throwing(Func<string, Exception> make) => new((token, _) => throw make(token));

    internal static PatLookups Faulting(Func<string, Exception> make) => new((token, _) =>
        ValueTask.FromException<PatIdentity?>(make(token)));

    internal static PatLookups Pending(TaskCompletionSource<PatIdentity?> source) => new((_, _) =>
        new ValueTask<PatIdentity?>(source.Task));

    internal static PatLookups Honouring() => new(async (_, cancellationToken) =>
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return null;
    });

    private ValueTask<PatIdentity?> Run(string token, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            tokens.Add(token);
        }

        return answer(token, cancellationToken);
    }
}
