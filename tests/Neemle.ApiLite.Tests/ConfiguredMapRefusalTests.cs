using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class ConfiguredMapRefusalTests
{
    private static readonly Dictionary<string, McpArgumentValidation.McpArgumentContract> MapArgument =
        new(System.StringComparer.Ordinal)
        {
            ["fields"] = new(McpArgumentValidation.TypeObject),
            ["title"] = new(McpArgumentValidation.TypeString),
        };


    [Fact(DisplayName = "HAZARD 1: a repeated map key is REFUSED, where it used to be silently last-wins")]
    public void A_repeated_map_key_is_refused_before_dispatch()
    {
        var refusal = PreDispatch("""{"fields":{"a":"first","a":"second"}}""");

        Assert.NotNull(refusal);
        Assert.Contains("Repeated map key", refusal);
        Assert.Contains("'fields.a'", refusal);
        Assert.Contains("a later null would silently REMOVE what an earlier occurrence asked for", refusal);
        Assert.Contains("nothing was written", refusal);
    }


    [Fact(DisplayName = "HAZARD 1: the driven shape that used to succeed — the value the caller would have got is not produced at all")]
    public void The_binder_refuses_the_same_repeated_key_and_binds_nothing()
    {
        var (ok, value, error) = Bind("""{"fields":{"a":"first","a":"second"}}""");

        Assert.False(ok);
        Assert.Null(value);
        Assert.Contains("Repeated map key", error);
    }


    [Fact(DisplayName = "HAZARD 1: the sharper half — a duplicate whose LATER occurrence is null would have UNSET what the earlier one set, and is refused too")]
    public void A_repeated_key_with_a_later_null_is_refused()
    {
        Assert.NotNull(PreDispatch("""{"fields":{"a":"keep me","a":null}}"""));
        Assert.False(Bind("""{"fields":{"a":"keep me","a":null}}""").Ok);
    }


    [Fact(DisplayName = "a key sent ONCE is not a repeat, so the refusal is about repetition and not about maps")]
    public void A_single_key_is_accepted_by_both_layers()
    {
        Assert.Null(PreDispatch("""{"fields":{"a":"first","b":"second"}}"""));

        var (ok, value, _) = Bind("""{"fields":{"a":"first","b":"second"}}""");
        Assert.True(ok);
        Assert.Equal(2, value!.Count);
    }


    [Fact(DisplayName = "HAZARD 2: a JSON number this server cannot represent is REFUSED inbound, where it used to bind as an infinity")]
    public void An_out_of_range_number_is_refused_before_dispatch()
    {
        var refusal = PreDispatch("""{"fields":{"size":1e400}}""");

        Assert.NotNull(refusal);
        Assert.Contains("Unusable numeric map value", refusal);
        Assert.Contains("'fields.size'", refusal);
        Assert.Contains("outside the range this server can represent", refusal);
    }


    [Fact(DisplayName = "HAZARD 2: the binder refuses it too, so no infinity can reach a document")]
    public void The_binder_refuses_the_out_of_range_number()
    {
        var (ok, value, error) = Bind("""{"fields":{"size":1e400}}""");

        Assert.False(ok);
        Assert.Null(value);
        Assert.Contains("outside the range this server can represent", error);
    }


    [Fact(DisplayName = "HAZARD 2, THE OTHER HALF, DRIVEN: an infinity is what JSON cannot express — this is why the value is refused on the way IN")]
    public void An_infinity_cannot_be_written_back_out_as_json()
    {
        using var buffer = new System.IO.MemoryStream();
        using var writer = new Utf8JsonWriter(buffer);
        writer.WriteStartObject();
        writer.WritePropertyName("size");

        Assert.Throws<System.ArgumentException>(() => writer.WriteNumberValue(double.PositiveInfinity));
    }


    [Fact(DisplayName = "a DECLARED number argument is refused for the same out-of-range literal — the clause that names this refusal was measured UNREACHABLE before this leaf")]
    public void A_declared_number_argument_is_refused_for_the_same_value()
    {
        var declared = new Dictionary<string, McpArgumentValidation.McpArgumentContract>(System.StringComparer.Ordinal)
        {
            ["aiEstimateHours"] = new(McpArgumentValidation.TypeNumber),
        };

        using var doc = JsonDocument.Parse("""{"aiEstimateHours":1e400}""");
        var refusal = McpArgumentValidation.ValidateNumericArguments("thing.update", declared, doc.RootElement);

        Assert.NotNull(refusal);
        Assert.Contains("Unusable numeric argument", refusal);
        Assert.Contains("outside the range this server can represent", refusal);
    }


    [Fact(DisplayName = "the measurement the predicate rests on, driven rather than assumed: TryGetDouble ACCEPTS 1e400 and answers an infinity, which is why asking it alone was not enough")]
    public void TryGetDouble_accepts_the_overflow_and_answers_an_infinity()
    {
        using var doc = JsonDocument.Parse("""{"over":1e400,"under":1e-400}""");

        Assert.True(doc.RootElement.GetProperty("over").TryGetDouble(out var over));
        Assert.False(double.IsFinite(over));
        Assert.False(McpArgumentValidation.Representable(doc.RootElement.GetProperty("over")));

        Assert.True(doc.RootElement.GetProperty("under").TryGetDouble(out var under));
        Assert.Equal(0d, under);
        Assert.True(McpArgumentValidation.Representable(doc.RootElement.GetProperty("under")));
    }


    [Fact(DisplayName = "a number this server CAN represent still binds, so the refusal is about the range and not about numbers")]
    public void An_ordinary_number_is_accepted_by_both_layers()
    {
        Assert.Null(PreDispatch("""{"fields":{"size":12.5}}"""));

        var (ok, value, _) = Bind("""{"fields":{"size":12.5}}""");
        Assert.True(ok);
        Assert.Equal(12.5, value!["size"]);
    }


    [Fact(DisplayName = "HAZARD 3: the refusal is CAPPED — a request carrying 20,000 offending keys no longer produces a refusal whose length the sender chose")]
    public void The_refusal_names_the_first_offenders_and_counts_the_rest()
    {
        var many = string.Join(",", Enumerable.Range(0, 20_000).Select(i => $"\"k{i:D5}\":{{}}"));
        var refusal = PreDispatch("{\"fields\":{" + many + "}}");

        Assert.NotNull(refusal);
        Assert.Contains("'fields.k00000'", refusal);
        Assert.Contains("'fields.k00009'", refusal);
        Assert.DoesNotContain("'fields.k00010'", refusal);
        Assert.Contains("and 19990 more not named here — 20000 in all", refusal);
        Assert.True(refusal!.Length < 2000,
            $"the refusal is {refusal.Length} characters; it is capped, so its length is a property of this "
            + "server rather than of the request");
    }


    [Fact(DisplayName = "the cap is not a truncation of the COUNT: a request under the cap names every offender and says nothing about a remainder")]
    public void A_short_list_is_named_in_full()
    {
        var refusal = PreDispatch("""{"fields":{"a":{},"b":[]}}""");

        Assert.NotNull(refusal);
        Assert.Contains("'fields.a' is an object", refusal);
        Assert.Contains("'fields.b' is an array", refusal);
        Assert.DoesNotContain("more not named here", refusal);
    }


    [Fact(DisplayName = "the cap applies to every list built out of the caller's own map, not only the non-scalar one")]
    public void The_cap_covers_all_three_caller_shaped_lists()
    {
        var manyDuplicates = string.Join(",",
            Enumerable.Range(0, 40).Select(i => $"\"d{i:D3}\":1,\"d{i:D3}\":2"));
        var duplicates = PreDispatch("{\"fields\":{" + manyDuplicates + "}}");
        Assert.Contains("and 30 more not named here — 40 in all", duplicates);

        var manyNumbers = string.Join(",", Enumerable.Range(0, 40).Select(i => $"\"n{i:D3}\":1e400"));
        var numbers = PreDispatch("{\"fields\":{" + manyNumbers + "}}");
        Assert.Contains("and 30 more not named here — 40 in all", numbers);
    }


    [Fact(DisplayName = "the three map refusals are DISTINCT literals, because they are three different caller mistakes with three different remedies")]
    public void The_three_map_refusals_do_not_collapse_into_one()
    {
        var duplicate = PreDispatch("""{"fields":{"a":1,"a":2}}""")!;
        var nonScalar = PreDispatch("""{"fields":{"a":{}}}""")!;
        var unusable = PreDispatch("""{"fields":{"a":1e400}}""")!;

        const string prefix = "Tool 'thing.update': ";
        var openings = new[] { duplicate, nonScalar, unusable }
            .Select(x =>
            {
                Assert.StartsWith(prefix, x, System.StringComparison.Ordinal);
                var rest = x[prefix.Length..];
                return rest[..rest.IndexOf(':', System.StringComparison.Ordinal)];
            })
            .ToList();

        Assert.Equal(3, openings.Distinct(System.StringComparer.Ordinal).Count());
        Assert.Equal(
            ["Non-scalar map value", "Repeated map key", "Unusable numeric map value"],
            openings.OrderBy(x => x, System.StringComparer.Ordinal).ToArray());
    }


    [Fact(DisplayName = "a repeated key is answered BEFORE the value shape, because a map with two values under one name has no value to judge")]
    public void The_duplicate_verdict_comes_first()
    {
        var refusal = PreDispatch("""{"fields":{"a":1,"a":{},"b":[]}}""")!;

        Assert.Contains("Repeated map key", refusal);
        Assert.DoesNotContain("Non-scalar map", refusal);
    }


    private static string? PreDispatch(string argumentsJson)
    {
        using var doc = JsonDocument.Parse(argumentsJson);
        return McpArgumentValidation.ValidateMapArguments("thing.update", MapArgument, doc.RootElement);
    }


    private static (bool Ok, IReadOnlyDictionary<string, object?>? Value, string Error) Bind(string argumentsJson)
    {
        using var doc = JsonDocument.Parse(argumentsJson);
        var ok = McpArgs.TryScalarMap(doc.RootElement, "fields", out var value, out var error);
        return (ok, value, error);
    }


}
