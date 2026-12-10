using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

public static class ApiHelpers
{
    public const string UnauthorizedText = "Unauthorized";

    public const string ForbiddenText = "Forbidden";

    // The one writer of a 401. It is an answer that reads the challenge the provider chain stashed when it executes (a
    // parameterless static cannot see the request any sooner); with no challenge it writes the bytes it always wrote.
    public static IResult Unauthorized() => new UnauthorizedAnswer();

    public static IResult Forbidden() => Error(StatusCodes.Status403Forbidden, ForbiddenText);

    public static IResult ToResult<T>(Outcome<T> outcome, Func<T?, IResult> ok) =>
        outcome.Error is { } e ? Error(StatusOf(e.Kind), e.Message) : ok(outcome.Value);

    public static int StatusOf(OutcomeErrorKind kind) => kind switch
    {
        OutcomeErrorKind.NotFound => StatusCodes.Status404NotFound,
        OutcomeErrorKind.Forbidden => StatusCodes.Status403Forbidden,
        OutcomeErrorKind.Conflict => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status400BadRequest,
    };

    public static IResult Error(int status, string message) =>
        Results.Text("{\"error\":\"" + McpWire.J(message) + "\"}", "application/json", null, status);
}

internal sealed class UnauthorizedAnswer : IResult, IStatusCodeHttpResult, IContentTypeHttpResult
{
    public int? StatusCode => StatusCodes.Status401Unauthorized;

    public string? ContentType => "application/json";

    public Task ExecuteAsync(HttpContext httpContext)
    {
        if (ChainStash.ChallengeOf(httpContext) is { } challenge)
            httpContext.Response.Headers.WWWAuthenticate = challenge.Render();
        return ApiHelpers.Error(StatusCodes.Status401Unauthorized, ApiHelpers.UnauthorizedText).ExecuteAsync(httpContext);
    }
}
