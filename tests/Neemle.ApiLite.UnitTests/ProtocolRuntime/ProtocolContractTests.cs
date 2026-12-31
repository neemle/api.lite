using Microsoft.Extensions.Primitives;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProtocolContractTests
{
    private static readonly Type[] TextsAndBytes =
        [typeof(string), typeof(StringValues), typeof(byte[]), typeof(bool), typeof(CallStatus)];

    [Theory(DisplayName = "[APIL-235 AC1] a contract is not generic and holds bytes and texts only")]
    [InlineData(typeof(OperationRequest))]
    [InlineData(typeof(CallResult))]
    public void A_contract_holds_bytes_and_texts_only(Type contract)
    {
        var held = Members(contract)
            .Concat(contract.GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType))
            .SelectMany(Leaves)
            .ToArray();

        Assert.False(contract.IsGenericType);
        Assert.NotEmpty(held);
        Assert.All(held, type => Assert.Contains(type, TextsAndBytes));
    }

    [Fact(DisplayName = "[APIL-235 AC1] a request holds every text sent for a parameter and the body as bytes")]
    public void A_request_holds_what_was_sent()
    {
        var values = new Dictionary<string, StringValues>(StringComparer.OrdinalIgnoreCase)
        {
            ["id"] = "7", ["tag"] = new string[] { "a", "b" },
        };
        byte[] body = [(byte)'{', (byte)'}'];

        var request = new OperationRequest(values, body);
        var bare = new OperationRequest(values, null);

        Assert.Same(values, request.Values);
        Assert.Equal(["a", "b"], request.Values["TAG"].ToArray());
        Assert.Same(body, request.Body);
        Assert.Null(bare.Body);
    }

    [Fact(DisplayName = "[APIL-235 AC1] a result carries a status and, only where given, a text, errors and a value")]
    public void A_result_carries_what_it_is_given()
    {
        ValidationError[] errors = [new("name", "required", "name is required")];
        byte[] value = [(byte)'1'];

        var bare = new CallResult(CallStatus.Ok);
        var full = new CallResult(CallStatus.BadRequest)
        {
            Text = "name is required", Errors = errors, Truncated = true, Value = value,
        };

        Assert.Equal(CallStatus.Ok, bare.Status);
        Assert.Null(bare.Text);
        Assert.Empty(bare.Errors);
        Assert.False(bare.Truncated);
        Assert.Null(bare.Value);
        Assert.Equal(CallStatus.BadRequest, full.Status);
        Assert.Equal("name is required", full.Text);
        Assert.Same(errors, full.Errors);
        Assert.True(full.Truncated);
        Assert.Same(value, full.Value);
    }

    [Fact(DisplayName = "[APIL-235 AC1] the statuses of a result are the eight of the design")]
    public void The_statuses_are_those_of_the_design() => Assert.Equal(
        ["Ok", "Unauthenticated", "Forbidden", "BadRequest", "NotFound", "Conflict", "StageAnswered", "Internal"],
        Enum.GetNames<CallStatus>());

    // What a member type is made of: the elements of the two read-only containers, the members of a validation error,
    // and otherwise the type itself.
    private static IEnumerable<Type> Leaves(Type type)
    {
        var container = type.IsGenericType ? type.GetGenericTypeDefinition() : null;
        if (container == typeof(IReadOnlyDictionary<,>) || container == typeof(IReadOnlyList<>))
            return type.GetGenericArguments().SelectMany(Leaves);
        return type == typeof(ValidationError) ? Members(type).SelectMany(Leaves) : [type];
    }

    private static IEnumerable<Type> Members(Type type) => type.GetProperties().Select(p => p.PropertyType)
        .Concat(type.GetFields().Select(f => f.FieldType));
}
