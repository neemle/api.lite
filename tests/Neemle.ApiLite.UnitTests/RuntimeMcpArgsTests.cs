using System.Text.Json;
using Xunit;
using static Neemle.ApiLite.Tests.McpDocuments;

namespace Neemle.ApiLite.Tests;

// APIL-20 P1 (Runtime, unit stage): the argument readers of McpArgs, each called with a value of every kind a
// caller can send, so that every branch of every reader answers once.
[Trait("Layer", "Unit")]
public sealed class RuntimeMcpArgsTests
{
    private static JsonElement Args(string json) => JsonDocument.Parse(json).RootElement;

    private static readonly JsonElement NotAnObject = Args("[1]");

    [Fact(DisplayName = "Str reads a string member and nothing else")]
    public void Str_reads_only_strings()
    {
        Assert.Equal("x", McpArgs.Str(Of("\"x\""), "a"));
        Assert.Null(McpArgs.Str(Of("1"), "a"));
        Assert.Null(McpArgs.Str(Of("\"x\""), "b"));
        Assert.Null(McpArgs.Str(NotAnObject, "a"));
        Assert.Equal("x", McpArgs.StrNonBlank(Of("\"x\""), "a"));
        Assert.Null(McpArgs.StrNonBlank(Of("\"  \""), "a"));
        Assert.Null(McpArgs.StrNonBlank(Of("null"), "a"));
    }

    [Fact(DisplayName = "ValueN reads any value, and absent and null both as null")]
    public void ValueN_reads_any_value()
    {
        Assert.NotNull(McpArgs.ValueN(Of("{\"k\":[1]}"), "a"));
        Assert.NotNull(McpArgs.ValueN(Of("0"), "a"));
        Assert.Null(McpArgs.ValueN(Of("null"), "a"));
        Assert.Null(McpArgs.ValueN(Of("1"), "b"));
        Assert.Null(McpArgs.ValueN(NotAnObject, "a"));
    }

    [Fact(DisplayName = "Echo spells null, a short value and a value cut at 80 characters")]
    public void Echo_cuts_at_eighty()
    {
        var eighty = new string('x', 80);

        Assert.Equal("(null)", McpArgs.Echo(null));
        Assert.Equal("abc", McpArgs.Echo("abc"));
        Assert.Equal(eighty, McpArgs.Echo(eighty));
        Assert.Equal(eighty + "…", McpArgs.Echo(eighty + "y"));
    }

    [Fact(DisplayName = "TryRefArg and TryRefField read a GUID, the empty string that clears, and refuse the rest")]
    public void Reference_arguments()
    {
        var id = Guid.NewGuid();
        Guid? target = Guid.NewGuid();

        Assert.True(McpArgs.TryRefArg(NotAnObject, "a", out var none, out _));
        Assert.Null(none);
        Assert.True(McpArgs.TryRefArg(Of("null"), "a", out none, out _));
        Assert.Null(none);
        Assert.False(McpArgs.TryRefArg(Of("1"), "a", out _, out var notString));
        Assert.Contains("a must be a GUID or an empty string to clear", notString);
        Assert.False(McpArgs.TryRefArg(Of("\"nope\""), "a", out _, out var notGuid));
        Assert.Contains("a must be a GUID", notGuid);
        Assert.True(McpArgs.TryRefArg(Of("\"\""), "a", out var empty, out _));
        Assert.Equal("", empty);
        Assert.True(McpArgs.TryRefArg(Of("\"" + id + "\""), "a", out var text, out _));
        Assert.Equal(id.ToString(), text);

        Assert.True(McpArgs.TryRefField(Of("null"), "a", ref target, out _));
        Assert.NotNull(target);
        Assert.True(McpArgs.TryRefField(Of("\"" + id + "\""), "a", ref target, out _));
        Assert.Equal(id, target);
        Assert.True(McpArgs.TryRefField(Of("\"\""), "a", ref target, out _));
        Assert.Null(target);
        Assert.False(McpArgs.TryRefField(Of("2"), "a", ref target, out var refused));
        Assert.Contains("must be a GUID", refused);
    }

    [Fact(DisplayName = "ClearableRef spells unchanged as null, cleared as the empty string, a value as its GUID")]
    public void ClearableRef_spells_the_three_states()
    {
        var id = Guid.NewGuid();

        Assert.Null(McpArgs.ClearableRef(Clearable<Guid>.Unchanged));
        Assert.Equal("", McpArgs.ClearableRef(Clearable<Guid>.Cleared));
        Assert.Equal(id.ToString(), McpArgs.ClearableRef(Clearable<Guid>.Of(id)));
    }

    [Fact(DisplayName = "Gid and GidN read a GUID string, and answer the empty GUID and null for anything else")]
    public void Gid_reads_guids()
    {
        var id = Guid.NewGuid();

        Assert.Equal(id, McpArgs.Gid(Of("\"" + id + "\""), "a"));
        Assert.Equal(Guid.Empty, McpArgs.Gid(Of("\"x\""), "a"));
        Assert.Equal(id, McpArgs.GidN(Of("\"" + id + "\""), "a"));
        Assert.Null(McpArgs.GidN(Of("\"x\""), "a"));
        Assert.Null(McpArgs.GidN(Of("1"), "a"));
    }

    [Fact(DisplayName = "TryGuid reads a UUID, treats absent, null and empty as unset, and refuses the rest")]
    public void TryGuid_reads_uuids()
    {
        var id = Guid.NewGuid();

        Assert.True(McpArgs.TryGuid(NotAnObject, "a", out var value, out _));
        Assert.Null(value);
        Assert.True(McpArgs.TryGuid(Of("1"), "b", out value, out _));
        Assert.Null(value);
        Assert.True(McpArgs.TryGuid(Of("null"), "a", out value, out _));
        Assert.Null(value);
        Assert.True(McpArgs.TryGuid(Of("\"\""), "a", out value, out _));
        Assert.Null(value);
        Assert.True(McpArgs.TryGuid(Of("\"" + id + "\""), "a", out value, out _));
        Assert.Equal(id, value);
        Assert.False(McpArgs.TryGuid(Of("true"), "a", out _, out var kind));
        Assert.StartsWith("a must be a UUID. ", kind);
        Assert.False(McpArgs.TryGuid(Of("\"zz\""), "a", out _, out var text));
        Assert.StartsWith("a must be a UUID; got \"zz\". ", text);
        Assert.Contains("Nothing was changed.", text);
    }

    [Fact(DisplayName = "Int, IntN and DblN read a number or a numeric string, and BoolN a boolean")]
    public void Numbers_and_booleans()
    {
        Assert.Equal(7, McpArgs.Int(Of("7"), "a"));
        Assert.Equal(0, McpArgs.Int(Of("\"x\""), "a"));
        Assert.Equal(8, McpArgs.IntN(Of("\"8\""), "a"));
        Assert.Null(McpArgs.IntN(Of("true"), "a"));
        Assert.Null(McpArgs.IntN(NotAnObject, "a"));
        Assert.Null(McpArgs.IntN(Of("1"), "b"));
        Assert.Equal(1.5, McpArgs.DblN(Of("1.5"), "a"));
        Assert.Equal(2.5, McpArgs.DblN(Of("\"2.5\""), "a"));
        Assert.Null(McpArgs.DblN(Of("\"x\""), "a"));
        Assert.Null(McpArgs.DblN(NotAnObject, "a"));
        Assert.Null(McpArgs.DblN(Of("1"), "b"));
        Assert.True(McpArgs.BoolN(Of("true"), "a"));
        Assert.False(McpArgs.BoolN(Of("false"), "a"));
        Assert.Null(McpArgs.BoolN(Of("\"true\""), "a"));
        Assert.Null(McpArgs.BoolN(NotAnObject, "a"));
        Assert.Null(McpArgs.BoolN(Of("true"), "b"));
    }

    [Fact(DisplayName = "TryClearableInt keeps the target for absent and null, clears it for the empty string")]
    public void TryClearableInt_reads_three_states()
    {
        int? target = 5;

        Assert.True(McpArgs.TryClearableInt(NotAnObject, "a", ref target, out _));
        Assert.True(McpArgs.TryClearableInt(Of("1"), "b", ref target, out _));
        Assert.True(McpArgs.TryClearableInt(Of("null"), "a", ref target, out _));
        Assert.Equal(5, target);
        Assert.True(McpArgs.TryClearableInt(Of("9"), "a", ref target, out _));
        Assert.Equal(9, target);
        Assert.True(McpArgs.TryClearableInt(Of("\"\""), "a", ref target, out _));
        Assert.Null(target);
    }

    [Fact(DisplayName = "TryClearableGuid tells unchanged, cleared and set apart and refuses what is neither")]
    public void TryClearableGuid_reads_three_states()
    {
        var id = Guid.NewGuid();

        Assert.True(McpArgs.TryClearableGuid(NotAnObject, "a", out var value, out _));
        Assert.True(value.IsUnchanged);
        Assert.True(McpArgs.TryClearableGuid(Of("1"), "b", out value, out _));
        Assert.True(value.IsUnchanged);
        Assert.True(McpArgs.TryClearableGuid(Of("null"), "a", out value, out _));
        Assert.True(value.IsUnchanged);
        Assert.True(McpArgs.TryClearableGuid(Of("\"\""), "a", out value, out _));
        Assert.True(value.IsCleared);
        Assert.True(McpArgs.TryClearableGuid(Of("\"" + id + "\""), "a", out value, out _));
        Assert.Equal(id, value.Value);
        Assert.False(McpArgs.TryClearableGuid(Of("[]"), "a", out _, out var kind));
        Assert.StartsWith("a must be a UUID, or an empty string to CLEAR it. ", kind);
        Assert.False(McpArgs.TryClearableGuid(Of("\"zz\""), "a", out _, out var text));
        Assert.StartsWith("a must be a UUID, or an empty string to CLEAR it; got \"zz\". ", text);
    }

    [Fact(DisplayName = "TryClearableInteger tells unchanged, cleared and set apart and refuses what is neither")]
    public void TryClearableInteger_reads_three_states()
    {
        Assert.True(McpArgs.TryClearableInteger(NotAnObject, "a", out var value, out _));
        Assert.True(value.IsUnchanged);
        Assert.True(McpArgs.TryClearableInteger(Of("1"), "b", out value, out _));
        Assert.True(value.IsUnchanged);
        Assert.True(McpArgs.TryClearableInteger(Of("null"), "a", out value, out _));
        Assert.True(value.IsUnchanged);
        Assert.True(McpArgs.TryClearableInteger(Of("4"), "a", out value, out _));
        Assert.Equal(4, value.Value);
        Assert.True(McpArgs.TryClearableInteger(Of("\"\""), "a", out value, out _));
        Assert.True(value.IsCleared);
        Assert.True(McpArgs.TryClearableInteger(Of("\"6\""), "a", out value, out _));
        Assert.Equal(6, value.Value);
        Assert.False(McpArgs.TryClearableInteger(Of("1.5"), "a", out _, out var fraction));
        Assert.Contains("a whole number, or an empty string to CLEAR it; got \"1.5\"", fraction);
        Assert.False(McpArgs.TryClearableInteger(Of("true"), "a", out _, out var kind));
        Assert.StartsWith("a must be a whole number, or an empty string to CLEAR it. ", kind);
        Assert.False(McpArgs.TryClearableInteger(Of("\"x\""), "a", out _, out var text));
        Assert.Contains("got \"x\"", text);
    }

    [Fact(DisplayName = "TryStrictNumericInteger reads a whole number, clears on the empty string, refuses the rest")]
    public void TryStrictNumericInteger_reads_three_states()
    {
        Assert.True(McpArgs.TryStrictNumericInteger(NotAnObject, "a", out var value, out _));
        Assert.True(value.IsUnchanged);
        Assert.True(McpArgs.TryStrictNumericInteger(Of("1"), "b", out value, out _));
        Assert.True(value.IsUnchanged);
        Assert.True(McpArgs.TryStrictNumericInteger(Of("null"), "a", out value, out _));
        Assert.True(value.IsUnchanged);
        Assert.True(McpArgs.TryStrictNumericInteger(Of("\"\""), "a", out value, out _));
        Assert.True(value.IsCleared);
        Assert.True(McpArgs.TryStrictNumericInteger(Of("3"), "a", out value, out _));
        Assert.True(value.IsSet);
        Assert.Equal(3, value.Value);
        Assert.False(McpArgs.TryStrictNumericInteger(Of("\"3\""), "a", out _, out var numeric));
        Assert.Contains("a whole-number JSON value, or an empty string to CLEAR it; got \"3\"", numeric);
        Assert.False(McpArgs.TryStrictNumericInteger(Of("2.5"), "a", out _, out var fraction));
        Assert.Contains("got \"2.5\"", fraction);
        Assert.False(McpArgs.TryStrictNumericInteger(Of("{}"), "a", out _, out var kind));
        Assert.DoesNotContain("got \"", kind);
    }

    [Fact(DisplayName = "TryStrictNumericDouble reads a finite number, clears on the empty string, refuses the rest")]
    public void TryStrictNumericDouble_reads_three_states()
    {
        Assert.True(McpArgs.TryStrictNumericDouble(NotAnObject, "a", out var value, out _));
        Assert.True(value.IsUnchanged);
        Assert.True(McpArgs.TryStrictNumericDouble(Of("1"), "b", out value, out _));
        Assert.True(value.IsUnchanged);
        Assert.True(McpArgs.TryStrictNumericDouble(Of("null"), "a", out value, out _));
        Assert.True(value.IsUnchanged);
        Assert.True(McpArgs.TryStrictNumericDouble(Of("\"\""), "a", out value, out _));
        Assert.True(value.IsCleared);
        Assert.True(McpArgs.TryStrictNumericDouble(Of("2.5"), "a", out value, out _));
        Assert.Equal(2.5, value.Value);
        Assert.False(McpArgs.TryStrictNumericDouble(Of("\"2.5\""), "a", out _, out var numeric));
        Assert.Contains("a finite JSON number, or an empty string to CLEAR it; got \"2.5\"", numeric);
        Assert.False(McpArgs.TryStrictNumericDouble(Of("1e999"), "a", out _, out var infinite));
        Assert.Contains("got \"1e999\"", infinite);
        Assert.False(McpArgs.TryStrictNumericDouble(Of("[]"), "a", out _, out var kind));
        Assert.DoesNotContain("got \"", kind);
    }

    [Fact(DisplayName = "StrictNumeric spells its three states")]
    public void StrictNumeric_states()
    {
        Assert.True(StrictNumeric<int>.Unchanged.IsUnchanged);
        Assert.True(StrictNumeric<int>.Cleared.IsCleared);
        var set = StrictNumeric<int>.Of(4);
        Assert.True(set.IsSet);
        Assert.False(set.IsCleared);
        Assert.Equal(ClearableState.Set, set.State);
        Assert.Equal(4, set.Value);
    }

    [Fact(DisplayName = "TryStrSet reads one string or an array of strings, and refuses a padded value and what "
        + "is not a set")]
    public void TryStrSet_reads_a_set()
    {
        Assert.True(McpArgs.TryStrSet(NotAnObject, "a", out var value, out _));
        Assert.Null(value);
        Assert.True(McpArgs.TryStrSet(Of("1"), "b", out value, out _));
        Assert.True(McpArgs.TryStrSet(Of("null"), "a", out value, out _));
        Assert.Null(value);
        Assert.True(McpArgs.TryStrSet(Of("\"x\""), "a", out value, out _));
        Assert.Equal(new[] { "x" }, value!);
        Assert.True(McpArgs.TryStrSet(Of("[\"x\",\"y\"]"), "a", out value, out _));
        Assert.Equal(new[] { "x", "y" }, value!);
        foreach (var padded in new[] { "\" x \"", "[\" x \",\"y\"]", "\"x \"", "[\"x\",\"\\ty\"]" })
        {
            Assert.False(McpArgs.TryStrSet(Of(padded), "a", out value, out var refused));
            Assert.Null(value);
            Assert.Equal("a must not contain values with leading or trailing whitespace.", refused);
        }
        Assert.False(McpArgs.TryStrSet(Of("\" \""), "a", out _, out var blank));
        Assert.StartsWith("a must not be blank; ", blank);
        Assert.False(McpArgs.TryStrSet(Of("[1]"), "a", out _, out var element));
        Assert.Equal("a must be an array of strings (or a single string); got a number element.", element);
        Assert.False(McpArgs.TryStrSet(Of("[\"x\",\" \"]"), "a", out _, out var blankElement));
        Assert.Equal("a must not contain blank values.", blankElement);
        Assert.False(McpArgs.TryStrSet(Of("[]"), "a", out _, out var empty));
        Assert.Equal(McpArgs.EmptySetArgumentMessage("a"), empty);
        Assert.False(McpArgs.TryStrSet(Of("true"), "a", out _, out var kind));
        Assert.Equal("a must be an array of strings (or a single string); got a boolean.", kind);
    }

    [Fact(DisplayName = "TryGuidSetIgnoringUnreadable keeps the readable GUIDs of an array and refuses a non-array")]
    public void TryGuidSet_reads_an_array()
    {
        var id = Guid.NewGuid();

        Assert.True(McpArgs.TryGuidSetIgnoringUnreadable(NotAnObject, "a", out var value, out _));
        Assert.Null(value);
        Assert.True(McpArgs.TryGuidSetIgnoringUnreadable(Of("1"), "b", out value, out _));
        Assert.True(McpArgs.TryGuidSetIgnoringUnreadable(Of("null"), "a", out value, out _));
        Assert.Null(value);
        Assert.True(McpArgs.TryGuidSetIgnoringUnreadable(Of("[\"" + id + "\",\"zz\",1]"), "a", out value, out _));
        Assert.Equal(new[] { id }, value!);
        Assert.False(McpArgs.TryGuidSetIgnoringUnreadable(Of("\"" + id + "\""), "a", out _, out var refused));
        Assert.StartsWith("a must be an array of UUIDs; got a string. ", refused);
    }

    private static bool Reader(JsonElement element, string path, out int value, out string error)
    {
        value = element.TryGetProperty("n", out var n) ? n.GetInt32() : -1;
        error = value < 0 ? McpArgs.ShapeMemberUnreadable(path, "n", "a number") : "";
        return value >= 0;
    }

    [Fact(DisplayName = "TryShapeSet reads an array of objects through the reader and names the element it refuses")]
    public void TryShapeSet_reads_records()
    {
        Assert.True(McpArgs.TryShapeSet<int>(NotAnObject, "a", Reader, out var value, out _));
        Assert.Null(value);
        Assert.True(McpArgs.TryShapeSet<int>(Of("1"), "b", Reader, out value, out _));
        Assert.True(McpArgs.TryShapeSet<int>(Of("null"), "a", Reader, out value, out _));
        Assert.Null(value);
        Assert.True(McpArgs.TryShapeSet<int>(Of("[{\"n\":1},{\"n\":2}]"), "a", Reader, out value, out _));
        Assert.Equal(new[] { 1, 2 }, value!);
        Assert.False(McpArgs.TryShapeSet<int>(Of("{}"), "a", Reader, out _, out var kind));
        Assert.StartsWith("a must be an array of objects; got a object. ", kind);
        Assert.False(McpArgs.TryShapeSet<int>(Of("[{\"n\":1},5]"), "a", Reader, out _, out var element));
        Assert.StartsWith("a[1] is a number, and every element of a must be an object. ", element);
        Assert.False(McpArgs.TryShapeSet<int>(Of("[{\"n\":1},{}]"), "a", Reader, out _, out var member));
        Assert.StartsWith("a[1] has no readable 'n': it must be present and a number. ", member);
        Assert.False(McpArgs.TryShapeSetAt<int>(Of("{}"), "a", "outer.a", Reader, out _, out var at));
        Assert.StartsWith("outer.a must be an array of objects", at);
    }

    [Fact(DisplayName = "TryDate reads a date string, treats absent, null and blank as unset, and refuses the rest")]
    public void TryDate_reads_dates()
    {
        Assert.True(McpArgs.TryDate(NotAnObject, "a", out var value, out _));
        Assert.Null(value);
        Assert.True(McpArgs.TryDate(Of("1"), "b", out value, out _));
        Assert.True(McpArgs.TryDate(Of("null"), "a", out value, out _));
        Assert.True(McpArgs.TryDate(Of("\"  \""), "a", out value, out _));
        Assert.Null(value);
        Assert.True(McpArgs.TryDate(Of("\"2026-08-01\""), "a", out value, out _));
        Assert.Equal(new DateTime(2026, 8, 1), value);
        Assert.False(McpArgs.TryDate(Of("5"), "a", out _, out var kind));
        Assert.StartsWith("a must be a date string like 2026-08-01", kind);
        Assert.False(McpArgs.TryDate(Of("\"soon\""), "a", out _, out var text));
        Assert.StartsWith("a is not a date: \"soon\". Use yyyy-MM-dd", text);
    }

    [Fact(DisplayName = "ArgumentNames and ArgumentKinds list the members of an object and nothing of any other value")]
    public void Names_and_kinds()
    {
        var args = Args("{\"s\":\"x\",\"n\":1,\"t\":true,\"f\":false,\"o\":{},\"r\":[],\"z\":null}");

        Assert.Equal(new[] { "s", "n", "t", "f", "o", "r", "z" }, McpArgs.ArgumentNames(args));
        Assert.Empty(McpArgs.ArgumentNames(NotAnObject));
        Assert.Empty(McpArgs.ArgumentKinds(NotAnObject));
        Assert.Equal(
            new[]
            {
                ("s", "string"), ("n", "number"), ("t", "boolean"), ("f", "boolean"), ("o", "object"), ("r", "array"),
                ("z", "null"),
            },
            McpArgs.ArgumentKinds(args).Select(p => (p.Key, p.Value)));
    }

    [Fact(DisplayName = "TryScalarMap and TryConfiguredMap read an object of scalars and refuse each other shape")]
    public void Configured_maps()
    {
        Assert.True(McpArgs.TryScalarMap(NotAnObject, "a", out var none, out _));
        Assert.Null(none);
        Assert.True(McpArgs.TryScalarMap(Of("null"), "a", out none, out _));
        Assert.Null(none);
        Assert.True(McpArgs.TryScalarMap(Of("{\"k\":\"v\",\"n\":1,\"b\":true}"), "a", out var map, out _));
        Assert.Equal(3, map!.Count);
        Assert.Equal("v", map["k"]);
        Assert.False(McpArgs.TryScalarMap(Of("[]"), "a", out _, out var plain));
        Assert.StartsWith("a must be an object whose values are scalars; got an array. ", plain);
        Assert.False(McpArgs.TryConfiguredMap(Of("1"), "a", true, out _, out var arrays));
        Assert.Contains("scalars or flat arrays of strings; got a number", arrays);
        Assert.False(McpArgs.TryConfiguredMap(Of("1"), "a", false, true, out _, out var objects));
        Assert.Contains("scalars or objects of scalars; got a number", objects);
        Assert.False(McpArgs.TryConfiguredMap(Of("1"), "a", true, true, out _, out var both));
        Assert.Contains("scalars, flat arrays of strings or objects of scalars; got a number", both);
    }

    [Fact(DisplayName = "a configured map refuses a duplicate member, a nested value it does not admit, a huge number")]
    public void Configured_map_members()
    {
        var duplicated = Args("{\"a\":{\"k\":1,\"k\":2,\"k\":3}}");
        var nested = Args("{\"a\":{\"k\":{\"x\":1},\"l\":[1],\"m\":null}}");
        var elements = Args("{\"a\":{\"k\":[\"x\",1]}}");
        var objects = Args("{\"a\":{\"k\":{\"x\":{}}}}");
        var big = Args("{\"a\":{\"k\":1e999}}");
        var admitted = Args("{\"a\":{\"k\":[\"x\"],\"o\":{\"x\":1},\"n\":12}}");

        Assert.False(McpArgs.TryConfiguredMap(duplicated, "a", true, true, out _, out var dup));
        Assert.Contains("'a.k'", dup);
        Assert.False(McpArgs.TryConfiguredMap(nested, "a", false, false, out _, out var scalar));
        Assert.Contains("a.k", scalar);
        Assert.False(McpArgs.TryConfiguredMap(elements, "a", true, false, out _, out var element));
        Assert.Contains("a.k", element);
        Assert.False(McpArgs.TryConfiguredMap(objects, "a", false, true, out _, out var member));
        Assert.Contains("a.k", member);
        Assert.False(McpArgs.TryConfiguredMap(big, "a", false, false, out _, out var range));
        Assert.Contains("a.k", range);
        Assert.True(McpArgs.TryConfiguredMap(admitted, "a", true, true, out var map, out _));
        Assert.IsType<ConfiguredFieldMap>(map);
        Assert.Equal(3, map!.Count);
    }
}
