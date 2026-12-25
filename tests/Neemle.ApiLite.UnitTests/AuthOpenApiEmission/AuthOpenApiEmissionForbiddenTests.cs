using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiEmissionForbiddenTests
{
    private const string Refusal = "ApiHelpers.Forbidden()";

    private static int Refusals(string endpoints, string route) =>
        GeneratedText.Compact(ModelRestRun.Action(endpoints, route)).Split(Refusal).Length - 1;

    private static string? Described(System.Text.Json.JsonElement responses, string status) =>
        responses.TryGetProperty(status, out var response)
            ? response.GetProperty("description").GetString()
            : null;

    [Theory(DisplayName = "[SEC][UC-030] [APIL-133 AC2 AC3] 403 is documented exactly where the generated endpoint "
                          + "asks something the application declared, with the texts the runtime answers")]
    [InlineData(false, "Plain", "plain", true, false)]
    [InlineData(false, "Current", "current", true, false)]
    [InlineData(false, "Permission", "allowed", true, true)]
    [InlineData(false, "Gate", "notes/{noteId}", true, true)]
    [InlineData(false, "Quiet", "quiet/{noteId}", true, false)]
    [InlineData(false, "Reach", "shelves/{shelfId}", true, true)]
    [InlineData(false, "Parent", "books/{bookId}", true, true)]
    [InlineData(false, "Public", "open", false, false)]
    [InlineData(true, "Quiet", "quiet/{noteId}", true, false)]
    [InlineData(true, "Reach", "shelves/{shelfId}", true, false)]
    [InlineData(true, "Parent", "books/{bookId}", true, false)]
    [InlineData(true, "Permission", "allowed/{noteId}", true, true)]
    public void The_document_asks_what_the_endpoint_asks(
        bool skips, string name, string route, bool needsCaller, bool forbids)
    {
        var built = AuthOpenApiEmissionModelSource.Controller(skips);

        var responses = built.Responses(name);

        Assert.Equal(needsCaller ? ApiHelpers.UnauthorizedText : null, Described(responses, "401"));
        Assert.Equal(forbids ? ApiHelpers.ForbiddenText : null, Described(responses, "403"));
        Assert.Equal(forbids, Refusals(built.Endpoints, route) > 1);
    }
}
