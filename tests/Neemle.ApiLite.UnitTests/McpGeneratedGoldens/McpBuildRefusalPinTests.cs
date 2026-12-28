using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-216 AC 3: the refusals of McpToolGenerator.Build that APIL-220 and APIL-221 move, each pinned with its id, its
// whole message and its (absent) location. The texts are written out here; none is built from the generator's.
[Trait("Layer", "Unit")]
public sealed class McpBuildRefusalPinTests
{
    private const string Where = "Refused.ThingController.Read ([McpTool(\"thing.read\")]): ";

    private const string Member = "a body is bound member by member from the SAME argument vocabulary a scalar is, and ";

    private const string Element =
        "an element is bound member by member from the SAME argument vocabulary a scalar is, and ";

    private const string Unbindable =
        ", which is neither an argument this wrapper can bind (Guid, string, int, double, bool, DateTime?, a set of "
        + "strings, a set of Guids or a Neemle.ApiLite.Clearable<Guid>/Neemle.ApiLite.Clearable<int>, each optionally "
        + "nullable) nor a positional body shape whose members are, and it is not marked [CurrentUser] or [CurrentPat]";

    private const string LongClearable =
        "Neemle.ApiLite.Clearable<T> is how an argument keeps its three answers apart — absent means UNCHANGED, "
        + "\"\" means CLEAR, and a value means SET — and only Guid and int have a reading that can tell those three "
        + "apart. long has none, so every call would bind to UNCHANGED and a caller asking to clear the field would "
        + "be told it was done";

    private const string NullableClearable =
        "Neemle.ApiLite.Clearable<System.Guid> already carries absence as its own UNCHANGED state, so the '?' adds a "
        + "FOURTH state no caller can send and no binder can produce. Drop the '?'";

    private const string LongStrict =
        "Neemle.ApiLite.StrictNumeric<T> selects strict JSON-number binding for int or double; long has no strict "
        + "numeric reader";

    private const string IntSet =
        "a set argument's ELEMENT is read as a string or Guid, or MEMBER BY MEMBER as a positional record — the same "
        + "three readings a lone argument has, one level further in. int is a type with no public constructor whose "
        + "parameters name its own properties, so there is no declared member list to walk: which members exist, "
        + "which are required, and what an absent one holds would all have to be guessed, and guessing them is "
        + "DESERIALIZING an element rather than BINDING it. Give it a positional constructor, or keep the tool "
        + "hand-written";

    private const string BothCallers =
        "parameter 'both' carries BOTH [CurrentUser] and [CurrentPat]. Those are two different values the wrapper "
        + "holds side by side — the id of the user this call acts as, and the token that authenticated it — and one "
        + "parameter cannot be bound from both";

    private const string TwoTokens =
        "the action declares more than one CancellationToken parameter ('first' and 'second'). The wrapper holds one "
        + "token, the abort token of the request, and a second parameter would be handed the same one: declare it "
        + "once";

    private const string TwiceTail =
        "). The generated catalogue entry would name it twice, and a caller sending it once would be read into both "
        + "slots — give each parameter its own argument name, or alias them apart";

    // (parameters, the whole message after the place of the tool)
    public static TheoryData<string, string> NotEmittable => new()
    {
        { "System.Uri address", "parameter 'address' is System.Uri" + Unbindable },
        { "Clearable<long> big", "parameter 'big' is Neemle.ApiLite.Clearable<long>: " + LongClearable },
        { "Clearable<Guid>? maybe",
            "parameter 'maybe' is Neemle.ApiLite.Clearable<System.Guid>?: " + NullableClearable },
        { "StrictNumeric<long> big", "parameter 'big' is Neemle.ApiLite.StrictNumeric<long>: " + LongStrict },
        { "List<int> numbers", "parameter 'numbers' is System.Collections.Generic.List<int>: " + IntSet },
        { "Owned body",
            "parameter 'body' is the body shape Refused.Owned, whose member 'Owner' is Refused.Owner — " + Member
            + "that type has no binder" },
        { "Big body",
            "parameter 'body' is the body shape Refused.Big, whose member 'Size' is Neemle.ApiLite.Clearable<long> — "
            + Member + LongClearable },
        { "Numbered body",
            "parameter 'body' is the body shape Refused.Numbered, whose member 'Numbers' is "
            + "System.Collections.Generic.IReadOnlyList<int> — " + Member + IntSet },
        { "IReadOnlyList<Owned> rows",
            "'rows' is a set whose element is the body shape Refused.Owned, whose member 'Owner' is Refused.Owner — "
            + Element + "that type has no binder" },
        { "[CurrentUser][CurrentPat] Guid both", BothCallers },
        { "CancellationToken first, CancellationToken second", TwoTokens },
        // The order: the parameters are read as declared and the first refusal is the only one.
        { "System.Uri address, [CurrentUser][CurrentPat] Guid both", "parameter 'address' is System.Uri" + Unbindable },
        { "[CurrentUser][CurrentPat] Guid both, System.Uri address", BothCallers },
        { "CancellationToken first, CancellationToken second, System.Uri address", TwoTokens },
    };

    [Theory(DisplayName = "[APIL-216] AC3 a parameter or member the wrapper cannot take is refused with this APILITE007")]
    [MemberData(nameof(NotEmittable))]
    public void A_refusal_is_the_pinned_id_and_message(string parameters, string message) =>
        AssertRefused(Source(parameters), "APILITE007", Where + message);

    // Of two names bound twice, the first in ordinal order is reported, whatever the order of the parameters.
    [Theory(DisplayName = "[APIL-216] AC3 an argument name bound twice is refused with this APILITE009")]
    [InlineData("Guid id, string? other", "Arguments = new[] { \"other = id\" }", "id", "id, other")]
    [InlineData("Guid id, Patch patch", "", "id", "id, patch.Id")]
    [InlineData(
        "string? zulu, string? other, string? alpha, string? also",
        "Arguments = new[] { \"other = zulu\", \"also = alpha\" }", "alpha", "alpha, also")]
    public void A_duplicate_argument_is_the_pinned_id_and_message(
        string parameters, string named, string argument, string slots) =>
        AssertRefused(
            Source(parameters, named), "APILITE009",
            Where + "two parameters both bind the MCP argument '" + argument + "' (" + slots + TwiceTail);

    [Fact(DisplayName = "[APIL-216] AC3 a parameter that cannot be taken is refused before a name bound twice")]
    public void A_binding_refusal_comes_before_the_duplicate_name() =>
        AssertRefused(
            Source("Guid id, string? other, System.Uri address", "Arguments = new[] { \"other = id\" }"),
            "APILITE007", Where + "parameter 'address' is System.Uri" + Unbindable);

    private static void AssertRefused(string source, string id, string message)
    {
        var compilation = GeneratorCompileHarness.Compile("Refused", source, McpGoldenReferences.All());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator());

        Assert.All(run.Result.Results, result => Assert.Null(result.Exception));
        var refused = Assert.Single(run.Diagnostics);
        Assert.Equal(id, refused.Id);
        Assert.Equal(DiagnosticSeverity.Error, refused.Severity);
        Assert.Equal(message, refused.GetMessage(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(Location.None, refused.Location);
    }

    private static string Source(string parameters, string named = "") => """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Refused
        {
            public sealed record Thing(Guid Id);

            public static class ThingView
            {
                public static string Render(Thing thing) => "";
            }

            public sealed record Owner;

            public sealed record Patch(string Id, string? Title);

            public sealed record Owned(string Title, Owner Owner);

            public sealed record Big(string Title, Clearable<long> Size);

            public sealed record Numbered(string Title, IReadOnlyList<int> Numbers);

            public sealed class ThingController
            {
                [McpTool("thing.read", Description = "d", Mask = "m", View = typeof(ThingView)/*named*/)]
                public Task<Outcome<Thing>> Read(/*parameters*/) => throw new NotImplementedException();
            }

            [McpToolHost]
            public partial class Host : McpHost;
        }
        """
        .Replace("/*named*/", named.Length == 0 ? "" : ", " + named, StringComparison.Ordinal)
        .Replace("/*parameters*/", parameters, StringComparison.Ordinal);
}
