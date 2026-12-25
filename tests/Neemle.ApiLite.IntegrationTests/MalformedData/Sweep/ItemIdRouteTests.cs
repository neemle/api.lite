using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection(nameof(SweepHost))]
public sealed class ItemIdRouteTests(SweepHost sweep)
{
    private const string Unknown = "11111111-1111-1111-1111-111111111111";
    private const string Known = "00000000-0000-0000-0000-000000000000";
    private const string Path = "/api/v1/sweep/items/";

    private async Task<SweepHost.Answer> Send(string verb, string id, string? user)
    {
        var site = await sweep.Rest("jsonlite");
        var request = SweepHost.Request(new HttpMethod(verb), Path + id, SweepHost.Utf8("""{"label":"x"}"""));
        if (user is not null) request.Headers.Add(SecHeaderAuthenticator.Header, user);
        return await site.Send(request);
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC1] a bad item id answers 400 naming the parameter, on read, replace "
                          + "and remove, and the action does not run")]
    [InlineData("GET", "id")]
    [InlineData("GET", "id/")]
    [InlineData("GET", "6850137070907324253")]
    [InlineData("PUT", "id")]
    [InlineData("PUT", "id/")]
    [InlineData("PUT", "6850137070907324253")]
    [InlineData("DELETE", "id")]
    [InlineData("DELETE", "id/")]
    [InlineData("DELETE", "6850137070907324253")]
    public async Task A_bad_item_id_is_refused(string verb, string id) =>
        Assert.Equal(
            new SweepHost.Answer(
                400, "application/json", """{"error":"route parameter 'id' must be a valid guid"}""", false),
            await Send(verb, id, SweepHost.User));

    [Theory(DisplayName = "[APIL-208 AC2] a well-formed id that matches nothing answers 404, a known one as before")]
    [InlineData("GET")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task A_well_formed_id_is_answered_as_before(string verb)
    {
        var missing = await Send(verb, Unknown, SweepHost.User);
        var known = await Send(verb, Known, SweepHost.User);

        Assert.Equal((404, """{"error":"Item not found"}"""), (missing.Status, missing.Text));
        Assert.Equal((200, true), (known.Status, known.Ran));
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC2] the credential is checked before the id: 401 without one")]
    [InlineData(null)]
    [InlineData("")]
    public async Task A_missing_credential_answers_before_the_bad_id(string? user)
    {
        var answer = await Send("DELETE", "id", user);

        Assert.Equal((401, """{"error":"Unauthorized"}""", false), (answer.Status, answer.Text, answer.Ran));
    }
}
