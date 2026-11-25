namespace Neemle.Api.Lite;

public readonly record struct OutcomeError(OutcomeErrorKind Kind, string Message)
{
    public static OutcomeError Validation(string message) => new(OutcomeErrorKind.Validation, message);
    public static OutcomeError Forbidden(string message) => new(OutcomeErrorKind.Forbidden, message);
    public static OutcomeError NotFound(string message) => new(OutcomeErrorKind.NotFound, message);
    public static OutcomeError Conflict(string message) => new(OutcomeErrorKind.Conflict, message);
}
