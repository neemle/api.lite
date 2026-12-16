namespace Neemle.ApiLite;

internal readonly struct PatPresented
{
    private PatPresented(AuthResult? answer, string token)
    {
        Answer = answer;
        Token = token;
    }

    internal static PatPresented Anonymous { get; } = new(AuthResult.Anonymous(), string.Empty);

    internal static PatPresented Refused { get; } = new(AuthResult.Failed(), string.Empty);

    internal AuthResult? Answer { get; }

    internal string Token { get; }

    internal static PatPresented Of(string token) => new(null, token);
}
