using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

public static class ApiHelpers
{
    public static IResult Unauthorized() => Error(StatusCodes.Status401Unauthorized, "Unauthorized");

    public static IResult Forbidden() => Error(StatusCodes.Status403Forbidden, "Forbidden");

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
