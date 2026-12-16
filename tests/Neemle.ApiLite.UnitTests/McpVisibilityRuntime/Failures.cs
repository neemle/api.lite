using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class Failures
{
    internal const string Secret = "host-hook-secret-text-of-any-type";

    internal static TheoryData<string> Types => new()
    {
        nameof(Exception),
        nameof(InvalidOperationException),
        nameof(OperationCanceledException),
        nameof(NullReferenceException),
        nameof(ArgumentException),
    };

    internal static Exception Of(string type) => type switch
    {
        nameof(InvalidOperationException) => new InvalidOperationException(Secret),
        nameof(OperationCanceledException) => new OperationCanceledException(Secret),
        nameof(NullReferenceException) => new NullReferenceException(Secret),
        nameof(ArgumentException) => new ArgumentException(Secret),
        _ => new Exception(Secret),
    };
}
