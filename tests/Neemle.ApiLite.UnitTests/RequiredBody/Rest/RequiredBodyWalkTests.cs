using System.Text;
using System.Text.Json;
using Xunit;
using static Neemle.ApiLite.Tests.ContextJsonBodyTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RequiredBodyWalkTests
{
    private const string Shape =
        """[{"name":[3,-1],"note":[0,-1],"lines":[2,1],"prices":[0,3]},[2,2],{"sku":[3,-1]},[2,-1]]""";

    private static Task<string?> Find(string body, bool ignoreCase = false) =>
        RequiredBody.FindAsync(Request(Encoding.UTF8.GetBytes(body), "application/json"), Shape, ignoreCase);

    [Theory(DisplayName = "[SEC][APIL-211 AC17] the first member left out or sent as null is named by its path")]
    [InlineData("""{"lines":[]}""", "name is required")]
    [InlineData("""{"name":null}""", "name must not be null")]
    [InlineData("""{"name":"a","lines":null}""", "lines must not be null")]
    [InlineData("""{"name":"a","lines":[{"sku":"s"},{}]}""", "lines[1].sku is required")]
    [InlineData("""{"name":"a","lines":[null]}""", "lines[0] must not be null")]
    [InlineData("""{"name":"a","prices":{"x":1,"y":null}}""", "prices.y must not be null")]
    [InlineData("""{/* c */"name":null,}""", "name must not be null")]
    public async Task A_violation_is_named(string body, string violation) =>
        Assert.Equal(ValidationResponse.ErrorBody(violation), await Find(body));

    [Theory(DisplayName = "[APIL-211 AC17] a body that carries what it must, or that the walk cannot read, is left to "
                          + "the reader")]
    [InlineData("""{"name":"a"}""")]
    [InlineData("""{"name":"a","note":null,"lines":[{"sku":"s"}],"prices":{"x":1},"extra":null}""")]
    [InlineData("""{"name":"a","lines":7,"prices":"no"}""")]
    [InlineData("""{"name":"a","lines":[7]}""")]
    [InlineData("[1]")]
    [InlineData("null")]
    [InlineData("{")]
    [InlineData("""{"name":"\ud800"}""")]
    public async Task Nothing_is_found(string body) => Assert.Null(await Find(body));

    [Theory(DisplayName = "[APIL-211 AC17] names are matched as the reader of the body matches them")]
    [InlineData("""{"NAME":"a"}""", true, null)]
    [InlineData("""{"NAME":"a"}""", false, "name is required")]
    [InlineData("""{"NAME":null}""", true, "name must not be null")]
    [InlineData("""{"other":1}""", true, "name is required")]
    public async Task Names_follow_the_case_rule(string body, bool ignoreCase, string? violation) =>
        Assert.Equal(violation is null ? null : ValidationResponse.ErrorBody(violation), await Find(body, ignoreCase));

    [Theory(DisplayName = "[APIL-211 AC17] a naming policy set on the options spells every name that states none "
                          + "of its own")]
    [InlineData("""{"name":"a","ID":1}""", null)]
    [InlineData("""{"Name":"a","ID":1}""", "name is required")]
    [InlineData("""{"name":"a"}""", "ID is required")]
    public async Task A_naming_policy_spells_the_names(string body, string? violation)
    {
        var request = Request(Encoding.UTF8.GetBytes(body), "application/json");

        var found = await RequiredBody.FindAsync(
            request, """[{"Name":[3,-1],"ID":[3,-1,1]}]""", false, 0, JsonNamingPolicy.CamelCase);

        Assert.Equal(violation is null ? null : ValidationResponse.ErrorBody(violation), found);
    }

    [Fact(DisplayName = "[SEC][APIL-211 AC17] a body deeper than 64 levels is walked as deep as its context allows")]
    public async Task A_deep_body_is_walked_to_the_context_depth()
    {
        var body = "{\"extra\":" + McpDocuments.Arrays(70) + "}";
        var request = Request(Encoding.UTF8.GetBytes(body), "application/json");

        var found = await RequiredBody.FindAsync(request, Shape, false, 100);

        Assert.Equal(ValidationResponse.ErrorBody("name is required"), found);
    }

    [Fact(DisplayName = "[APIL-211 AC17] bytes that are not text are left to the reader, and the body stays readable")]
    public async Task The_body_is_left_as_sent()
    {
        var request = Request([0x22, 0xC3, 0x28, 0x22], "application/json");

        Assert.Null(await RequiredBody.FindAsync(request, Shape, false));

        Assert.Equal(0, request.Body.Position);
        Assert.Equal(4, request.Body.Length);
    }

    [Fact(DisplayName = "[SEC][APIL-211 AC17] a dictionary key in a path is cut like other echoed text")]
    public async Task A_long_key_is_cut()
    {
        var key = new string('k', 200);

        var found = await Find("{\"name\":\"a\",\"prices\":{\"" + key + "\":null}}");

        Assert.Equal(ValidationResponse.ErrorBody("prices." + McpArgs.Echo(key) + " must not be null"), found);
    }
}
