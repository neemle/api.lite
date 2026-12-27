using System.Text;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-72, finding F-72-1: the walk keeps nothing for an element it does not look into, and the elements of a list
// wait as one entry, so a body of many small elements costs no path and no queue entry for each of them.
[Trait("Layer", "Unit")]
public sealed class RequiredBodyWalkMemoryTests
{
    private const int Count = 100_000;

    // Over what the walk of a whole list costs, and under one path string (32 bytes or more) for each element.
    private const long Ceiling = 16L * Count;

    private const int Warmups = 3;

    private const int Attempts = 10;

    // No "held" member: the same body is copied, parsed and checked alike, and nothing under "held" is walked.
    private const string Unwalked = """[{"name":[3,-1]}]""";

    private const string Scalars = """[{"name":[3,-1],"held":[0,1]},[2,-1]]""";

    private const string Objects = """[{"name":[3,-1],"held":[0,1]},[2,2],{"sku":[3,-1]}]""";

    [Theory(DisplayName = "[SEC][APIL-72 F-72-1] the walk allocates nothing for each element it does not look into, "
                          + "and none for those behind the first answer")]
    [InlineData("numbers", Scalars, "[", "0", "]", null)]
    [InlineData("nulls a list takes", """[{"name":[3,-1],"held":[0,1]},[0,-1]]""", "[", "null", "]", null)]
    [InlineData("values of a dictionary", Scalars, "{", "\"k#\":0", "}", null)]
    [InlineData("arrays where objects are expected", Objects, "[", "[]", "]", null)]
    [InlineData("objects, the first lacks a member", Objects, "[", "{}", "]", "held[0].sku is required")]
    public async Task An_element_costs_nothing(
        string what, string shape, string open, string element, string close, string? violation)
    {
        var held = string.Join(",", Enumerable.Range(0, Count).Select(at => element.Replace("#", at.ToString())));
        var body = Encoding.UTF8.GetBytes("{\"name\":\"a\",\"held\":" + open + held + close + "}");
        var answer = violation is null ? null : ValidationResponse.ErrorBody(violation);

        var unwalked = await Least(body, Unwalked, null, 0);
        var walked = await Least(body, shape, answer, unwalked + Ceiling);

        Assert.True(
            walked - unwalked < Ceiling,
            $"{what}: the walk allocated at least {walked - unwalked} bytes for {Count} elements");
    }

    [Fact(DisplayName = "[APIL-72 F-72-1] the entries of nested lists and dictionaries come level by level")]
    public async Task The_order_is_level_by_level()
    {
        const string shape =
            """[{"first":[0,1],"groups":[0,2],"last":[0,1]},{"id":[3,-1],"tags":[0,4]},[2,3],[2,1],[2,-1]]""";
        const string body = """
            {"first":{"tags":["t",null]},
             "groups":[[{"id":1,"tags":[null]},null,{}],null,{"x":null,"y":{"tags":[]}},[],[{}]],
             "last":{}}
            """;

        var found = await RequiredBody.FindAllAsync(Request(Encoding.UTF8.GetBytes(body)), shape, false);

        Assert.Equal(
            [
                "first.id is required",
                "groups[1] must not be null",
                "last.id is required",
                "first.tags[1] must not be null",
                "groups[0][1] must not be null",
                "groups[2].x must not be null",
                "groups[0][2].id is required",
                "groups[2].y.id is required",
                "groups[4][0].id is required",
                "groups[0][0].tags[0] must not be null",
            ],
            found.Select(error => error.Message));
        Assert.All(found, error => Assert.StartsWith(error.Field + " ", error.Message, StringComparison.Ordinal));
    }

    [Theory(DisplayName = "[APIL-72 F-72-1] a value of another kind than the shape expects is left to the reader")]
    [InlineData("""[[2,-1]]""", "7")]
    [InlineData("""[{"first":[0,1]},{"id":[3,-1]}]""", """{"first":[]}""")]
    [InlineData("""[[2,1],{"sku":[3,-1]}]""", """[7,[],[{}]]""")]
    public async Task Another_kind_is_not_looked_into(string shape, string body) =>
        Assert.Null(await RequiredBody.FindAsync(Request(Encoding.UTF8.GetBytes(body)), shape, false));

    [Theory(DisplayName = "[APIL-72 F-72-1] a member of a nested object sent as null is named by its whole path")]
    [InlineData("""[{"lines":[0,1]},[2,2],{"sku":[3,-1]}]""", """{"lines":[{"sku":null}]}""",
        "lines[0].sku must not be null")]
    public async Task A_nested_null_member_is_named(string shape, string body, string violation) =>
        Assert.Equal(
            ValidationResponse.ErrorBody(violation),
            await RequiredBody.FindAsync(Request(Encoding.UTF8.GetBytes(body)), shape, false));

    private static HttpRequest Request(byte[] body)
    {
        var context = new DefaultHttpContext();
        context.Request.ContentType = "application/json";
        context.Request.Body = new MemoryStream(body);
        return context.Request;
    }

    // GC.GetAllocatedBytesForCurrentThread is not exact: a warm window can read a few KB too many (see
    // PerfRouteTokenReaderTests), and a pooled buffer taken by another test is allocated anew. A per-element cost is
    // megabytes in EVERY window, so the least of up to Attempts windows is judged.
    private static async Task<long> Least(byte[] body, string shape, string? answer, long enough)
    {
        for (var warm = 0; warm < Warmups; warm++) await RequiredBody.FindAsync(Request(body), shape, false);
        var least = long.MaxValue;
        for (var window = 0; window < Attempts && least >= enough; window++)
        {
            var request = Request(body);
            var before = GC.GetAllocatedBytesForCurrentThread();
            var search = RequiredBody.FindAsync(request, shape, false);
            var spent = GC.GetAllocatedBytesForCurrentThread() - before;
            // Done without leaving this thread, so all of its allocations are in the figure.
            Assert.True(search.IsCompletedSuccessfully);
            Assert.Equal(answer, await search);
            least = Math.Min(least, spent);
        }

        return least;
    }
}
