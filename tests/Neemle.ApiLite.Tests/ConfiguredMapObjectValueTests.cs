using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class ConfiguredMapObjectValueTests
{
    private const string Place = """{"lat":50.45,"lng":30.52,"zoom":12,"address":"Kyiv","mapType":"roadmap"}""";


    private static (bool Ok, IReadOnlyDictionary<string, object?>? Value, string Error) Bind(
        string json, bool arrays, bool objects)
    {
        using var doc = JsonDocument.Parse(json);
        var ok = McpArgs.TryConfiguredMap(doc.RootElement, "fields", arrays, objects, out var value, out var error);
        return (ok, value, error);
    }

    private static string? PreDispatch(string json, bool arrays, bool objects)
    {
        var declared = new Dictionary<string, McpArgumentValidation.McpArgumentContract>(StringComparer.Ordinal)
        {
            ["fields"] = new(
                McpArgumentValidation.TypeObject, AllowsStringArrayValues: arrays, AllowsObjectValues: objects),
        };
        using var doc = JsonDocument.Parse(json);
        return McpArgumentValidation.ValidateMapArguments("some.tool", declared, doc.RootElement);
    }
    [Fact(DisplayName = "a container that opts in to objects binds an object of scalars to the carrier, beside the scalars and arrays it always bound")]
    public void The_opted_binder_admits_an_object_of_scalars()
    {
        var (ok, value, error) = Bind("{\"fields\":{\"place\":" + Place + ",\"name\":\"x\",\"tags\":[\"a\"]}}", true, true);

        Assert.True(ok, error);
        var place = Assert.IsType<FieldObjectValue>(value!["place"]);
        Assert.Equal(["address", "lat", "lng", "mapType", "zoom"], place.Members.Select(m => m.Key).ToArray());
        Assert.Equal("x", value["name"]);
        Assert.Equal(["a"], Assert.IsAssignableFrom<IEnumerable<string>>(value["tags"]).ToArray());
    }


    [Fact(DisplayName = "without the opt-in an object value is refused exactly as before, by the binder and by the pre-dispatch door alike")]
    public void The_unopted_binder_still_refuses_an_object()
    {
        var (ok, value, error) = Bind("{\"fields\":{\"place\":" + Place + "}}", false, false);

        Assert.False(ok);
        Assert.Null(value);
        Assert.Contains("Non-scalar map value", error, StringComparison.Ordinal);
        Assert.Contains("'fields.place' is an object", error, StringComparison.Ordinal);

        var gate = PreDispatch("{\"fields\":{\"place\":" + Place + "}}", false, false);
        Assert.Equal("Tool 'some.tool': " + error, gate);

        var arraysOnly = Bind("{\"fields\":{\"place\":" + Place + "}}", true, false);
        Assert.False(arraysOnly.Ok);
        Assert.Contains("Non-scalar map value", arraysOnly.Error, StringComparison.Ordinal);
    }


    [Theory(DisplayName = "an opted-in container refuses an object whose member is nested, an array or null, naming the key and the member, and both doors agree")]
    [InlineData("{\"inner\":{\"a\":1},\"lat\":1}", "inner")]
    [InlineData("{\"inner\":[1],\"lat\":1}", "inner")]
    [InlineData("{\"inner\":null,\"lat\":1}", "inner")]
    public void The_opted_binder_refuses_a_non_scalar_member(string place, string member)
    {
        var json = "{\"fields\":{\"place\":" + place + "}}";

        var (ok, value, error) = Bind(json, true, true);

        Assert.False(ok);
        Assert.Null(value);
        Assert.Contains("Unusable configured object value", error, StringComparison.Ordinal);
        Assert.Contains("'fields.place'", error, StringComparison.Ordinal);
        Assert.Contains("\"" + member + "\"", error, StringComparison.Ordinal);
        Assert.Equal("Tool 'some.tool': " + error, PreDispatch(json, true, true));
    }


    [Fact(DisplayName = "the object opt-in is a separate arm: it admits no array, and the array opt-in admits no object")]
    public void The_two_opt_ins_are_independent()
    {
        var arrayUnderObjectsOnly = Bind("{\"fields\":{\"tags\":[\"a\"]}}", false, true);
        Assert.False(arrayUnderObjectsOnly.Ok);
        Assert.Contains("Non-scalar map value", arrayUnderObjectsOnly.Error, StringComparison.Ordinal);

        var objectUnderArraysOnly = Bind("{\"fields\":{\"place\":" + Place + "}}", true, false);
        Assert.False(objectUnderArraysOnly.Ok);
    }


    [Fact(DisplayName = "the argument-level refusal and the declared expectation name objects only where the container opted in")]
    public void The_published_expectations_follow_the_flag()
    {
        Assert.Contains(
            "must be an object whose values are scalars, flat arrays of strings or objects of scalars; got a string",
            Bind("""{"fields":"text"}""", true, true).Error, StringComparison.Ordinal);
        Assert.Contains(
            "must be an object whose values are scalars or flat arrays of strings; got a string",
            Bind("""{"fields":"text"}""", true, false).Error, StringComparison.Ordinal);

        foreach (var (objects, expected) in new[] { (true, true), (false, false) })
        {
            var declared = new Dictionary<string, McpArgumentValidation.McpArgumentContract>(StringComparer.Ordinal)
            {
                ["fields"] = new(McpArgumentValidation.TypeObject, AllowsObjectValues: objects),
            };
            var refusal = McpArgumentValidation.ValidateKinds(
                "some.tool", declared, [new("fields", McpArgumentValidation.KindString)])!;

            Assert.Equal(expected, refusal.Contains("or objects of scalars", StringComparison.Ordinal));
        }
    }


    [Fact(DisplayName = "the opt-in survives the projection DeclaredArgContracts is built from and defaults to false on both carriers")]
    public void The_object_flag_survives_the_projection()
    {
        var contracts = McpArgumentValidation.Contracts(new McpToolSpec(
            "thing.update",
            "update one thing",
            [
                new("fields", McpArgumentValidation.TypeObject, false, null, AllowsObjectValues: true),
                new("scalars", McpArgumentValidation.TypeObject, false, null),
            ]));

        Assert.True(contracts["fields"].AllowsObjectValues);
        Assert.False(contracts["scalars"].AllowsObjectValues);
        Assert.False(new McpToolArgumentSpec("fields", "object", false, null).AllowsObjectValues);
        Assert.False(new McpArgumentValidation.McpArgumentContract("object").AllowsObjectValues);
        Assert.False(new McpConfiguredMapAttribute().AllowsObjectValues);
    }


}
