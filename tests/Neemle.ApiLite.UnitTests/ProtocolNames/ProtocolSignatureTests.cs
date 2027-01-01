using Xunit;
using static Neemle.ApiLite.Tests.NamesFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProtocolSignatureTests
{
    private const string Answers =
        "it returns IResult, which only REST can answer; return Task<Outcome<T>> or remove the marker";

    private const string Streams =
        "it returns IAsyncEnumerable, which no protocol serves; return Task<Outcome<T>> or remove the marker";

    private static string[] Marked(string signature, string declarations = "") => Errors(
        declarations + Controller(
            "OrdersController", "[Grpc] [Get(\"one\")] public " + signature + " => default!;"));

    [Theory(DisplayName = "[APIL-273 AC4] an IResult return is refused, as a task or not")]
    [InlineData("Task<IResult> Read()")]
    [InlineData("IResult Read()")]
    [InlineData("ValueTask<IResult> Read()")]
    [InlineData("Task<Microsoft.AspNetCore.Http.HttpResults.Ok<string>> Read()")]
    public void A_result_answer_is_refused(string signature) => Assert.Equal(
        [Refused("Shop.OrdersController.Read", "gRPC", Answers)], Marked(signature));

    [Theory(DisplayName = "[APIL-273 AC4] an IAsyncEnumerable return is refused, a type that implements it too")]
    [InlineData("IAsyncEnumerable<int> Read()", "")]
    [InlineData("Task<IAsyncEnumerable<int>> Read()", "")]
    [InlineData("Feed Read()", "public abstract class Feed : IAsyncEnumerable<int> { "
        + "public abstract IAsyncEnumerator<int> GetAsyncEnumerator(CancellationToken ct); }")]
    public void A_stream_answer_is_refused(string signature, string declarations) => Assert.Equal(
        [Refused("Shop.OrdersController.Read", "gRPC", Streams)], Marked(signature, declarations));

    [Fact(DisplayName = "[APIL-273 AC4] an HttpContext parameter is refused by each protocol")]
    public void A_context_parameter_is_refused()
    {
        var errors = Errors(Controller("OrdersController", """
            [Grpc] [Soap] [Get("one")] public Task<Outcome<string>> Read(HttpContext context) => null!;
            """));

        const string Reason = "it takes the HttpContext parameter 'context', which only a REST request has; remove "
            + "the parameter or the marker";
        Assert.Equal(
            [
                Refused("Shop.OrdersController.Read", "SOAP", Reason),
                Refused("Shop.OrdersController.Read", "gRPC", Reason),
            ],
            errors);
    }

    [Theory(DisplayName = "[APIL-273 AC4] a type REST's codec cannot read is refused with the place and the reason")]
    [InlineData("[Post(\"\")] public Task<Outcome<string>> Read(Keys keys)",
        "keys.byNumber: the keys of a dictionary must be strings")]
    [InlineData("[Get(\"\")] public Task<Outcome<IComparable>> Read()",
        "result: 'System.IComparable' has no JSON shape REST reads")]
    public void An_unreadable_type_is_refused(string action, string reason)
    {
        var errors = Errors(
            "public sealed record Keys(Dictionary<int, string> ByNumber);"
            + Controller("OrdersController", "[Soap] " + action + " => null!;"));

        Assert.Equal(
            [Refused("Shop.OrdersController.Read", "SOAP",
                "REST's JSON codec cannot read a type of it, at " + reason
                    + "; change that type or remove the marker")],
            errors);
    }

    [Theory(DisplayName = "[APIL-273 AC4] an action that answers an Outcome or a plain Task is not refused")]
    [InlineData("Task<Outcome<string>> Read()")]
    [InlineData("Task Read()")]
    [InlineData("ValueTask Read()")]
    [InlineData("int[] Read()")]
    public void A_carried_answer_is_not_refused(string signature) => Assert.Empty(Marked(signature));
}
