using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 P1 (Runtime, unit stage): Outcome, OutcomeError and ApiHelpers called directly, every factory, every kind.
[Trait("Layer", "Unit")]
public sealed class RuntimeOutcomeAndHelpersTests
{
    // The 401 answer reads the request when it executes (it carries the challenge the provider chain stashed), so it is
    // executed into a context and its body read back; every other answer is the content result it always was.
    private static string? Content(IResult result)
    {
        if (result is not UnauthorizedAnswer) return Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ContentHttpResult>(result).ResponseContent;
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider(),
        };
        context.Response.Body = new MemoryStream();
        result.ExecuteAsync(context).GetAwaiter().GetResult();
        return System.Text.Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
    }

    [Fact(DisplayName = "Ok and Created carry the value and no error; only Created answers 201")]
    public void Ok_and_created_carry_the_value()
    {
        var ok = Outcome<string>.Ok("a");
        var created = Outcome<string>.Created("b");

        Assert.True(ok.IsOk);
        Assert.False(ok.IsCreated);
        Assert.Equal(200, ok.OkStatusCode);
        Assert.Equal("a", ok.Value);
        Assert.Null(ok.Error);
        Assert.True(created.IsOk);
        Assert.True(created.IsCreated);
        Assert.Equal(201, created.OkStatusCode);
        Assert.Equal("b", created.Value);
    }

    [Theory(DisplayName = "each failure factory carries its own kind and message, no value, and is not ok")]
    [InlineData(OutcomeErrorKind.Validation)]
    [InlineData(OutcomeErrorKind.Forbidden)]
    [InlineData(OutcomeErrorKind.NotFound)]
    [InlineData(OutcomeErrorKind.Conflict)]
    public void Each_failure_carries_its_kind(OutcomeErrorKind kind)
    {
        var outcome = kind switch
        {
            OutcomeErrorKind.Validation => Outcome<string>.Invalid("m"),
            OutcomeErrorKind.Forbidden => Outcome<string>.Forbidden("m"),
            OutcomeErrorKind.NotFound => Outcome<string>.NotFound("m"),
            _ => Outcome<string>.Conflict("m"),
        };
        var error = kind switch
        {
            OutcomeErrorKind.Validation => OutcomeError.Validation("m"),
            OutcomeErrorKind.Forbidden => OutcomeError.Forbidden("m"),
            OutcomeErrorKind.NotFound => OutcomeError.NotFound("m"),
            _ => OutcomeError.Conflict("m"),
        };

        Assert.False(outcome.IsOk);
        Assert.False(outcome.IsCreated);
        Assert.Null(outcome.Value);
        Assert.Equal(new OutcomeError(kind, "m"), outcome.Error);
        Assert.Equal(new OutcomeError(kind, "m"), error);
        Assert.Equal(outcome, Outcome<string>.Fail(error));
    }

    [Theory(DisplayName = "an outcome kind maps to its status, and a kind that is none of the three answers 400")]
    [InlineData(OutcomeErrorKind.Validation, 400)]
    [InlineData(OutcomeErrorKind.Forbidden, 403)]
    [InlineData(OutcomeErrorKind.NotFound, 404)]
    [InlineData(OutcomeErrorKind.Conflict, 409)]
    [InlineData((OutcomeErrorKind)99, 400)]
    public void A_kind_maps_to_a_status(OutcomeErrorKind kind, int status) =>
        Assert.Equal(status, ApiHelpers.StatusOf(kind));

    [Theory(DisplayName = "the unauthorized and forbidden answers are JSON error bodies with their status")]
    [InlineData(401, "Unauthorized")]
    [InlineData(403, "Forbidden")]
    public void The_fixed_answers_are_json_errors(int status, string message)
    {
        var result = status == 401 ? ApiHelpers.Unauthorized() : ApiHelpers.Forbidden();

        Assert.Equal(status, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        Assert.Equal("application/json", Assert.IsAssignableFrom<IContentTypeHttpResult>(result).ContentType);
        Assert.Equal(
            "{\"error\":\"" + message + "\"}", Content(result));
    }

    [Fact(DisplayName = "an error answer escapes its message as JSON")]
    public void An_error_answer_escapes_the_message()
    {
        var result = ApiHelpers.Error(422, "a \"quoted\" \\ line\nbreak");

        Assert.Equal(422, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        Assert.Equal(
            "{\"error\":\"a \\\"quoted\\\" \\\\ line\\nbreak\"}",
            Content(result));
    }

    [Fact(DisplayName = "ToResult answers the ok result for a value and the mapped error for a failure")]
    public void To_result_answers_the_value_or_the_error()
    {
        var ok = ApiHelpers.ToResult(Outcome<int>.Ok(7), v => Results.Text("v" + v));
        var missing = ApiHelpers.ToResult(Outcome<int>.NotFound("gone"), _ => throw new InvalidOperationException());

        Assert.Equal("v7", Content(ok));
        Assert.Equal(404, Assert.IsAssignableFrom<IStatusCodeHttpResult>(missing).StatusCode);
        Assert.Equal("{\"error\":\"gone\"}", Content(missing));
    }

    [Fact(DisplayName = "the open admission stage admits every request")]
    public async Task The_open_stage_admits()
    {
        Assert.True(await new OpenAdmissionStage().AdmitAsync(new DefaultHttpContext()));
    }
}
