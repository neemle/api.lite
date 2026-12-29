using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// THROWAWAY (APIL-221): MCP argument shapes and refusals the goldens do not hold. Nothing is asserted about the
// output: it is recorded, and the workflow compares the records of the base generator with those of the head one.
public sealed class QaCorpusTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;
        using Neemle.JsonLite;
        using Must = System.Text.Json.Serialization.JsonRequiredAttribute;

        namespace Qa
        {
            public sealed record Thing(Guid Id);
            public static class ThingView { public static string Render(Thing t) => ""; }
            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public partial class Context : System.Text.Json.Serialization.JsonSerializerContext { }
            public sealed class SessionPat { }
            public sealed record Owner;
            public sealed record Line(string Label, double Amount);
            public sealed record Scalars(Guid Id, Guid? MaybeId, string Name, string? Maybe, int Count, int? Some,
                double Ratio, double? Weight, bool Flag, bool? Tri, DateTime? Since, JsonLiteValue? Payload,
                JsonLiteValue Raw);
            public sealed record States(Clearable<Guid> Keeper, Clearable<int> Rank, StrictNumeric<int> Quota,
                StrictNumeric<double> Share);
            public sealed record Sets(IReadOnlyList<string> Tags, IReadOnlyList<string>? Labels, List<string?> Holes,
                IReadOnlyList<Guid> Ids, List<Guid>? Others, IReadOnlyList<Line> Lines, IReadOnlyList<Line>? Extra);
            public sealed record Marked([property: Must] string? A, [property: JsonLiteRequired] int? B,
                [property: Must] IReadOnlyList<string>? C, [property: JsonLiteRequired] IReadOnlyList<Guid>? D,
                [property: JsonLiteRequired] IReadOnlyList<Line>? E, [property: Must] Guid? F,
                [property: JsonLiteRequired] DateTime? G,
                [property: McpConfiguredMap, JsonLiteRequired] ConfiguredFieldMap? H,
                [property: JsonLiteRequired] bool? I, [property: JsonLiteRequired] double? J);
            public sealed record Ruled([property: Required, MaxLength(8)] string Title,
                [property: Email] string? Mail, [property: Required, Must] string? Reason,
                [property: ApiParam("copies")] int Copies, [property: Required] IReadOnlyList<string> Tags);
        #nullable disable
            public sealed record Oblivious(string Name, IReadOnlyList<string> Tags, List<Guid> Ids,
                IReadOnlyList<Line> Lines, [property: JsonLiteRequired] string Must,
                [property: JsonLiteRequired] IReadOnlyList<string> Musts, int? Count);
        #nullable restore
            public readonly record struct Small(int A, string? B);
            public sealed record Maps([property: McpConfiguredMap] ConfiguredFieldMap? Fields,
                [property: McpConfiguredMap(AllowsStringArrayValues = true, AllowsObjectValues = true)]
                IReadOnlyDictionary<string, object?>? Extra,
                [property: McpConfiguredMap] IReadOnlyDictionary<string, object?>? Plain);
            public sealed record Owned(string Title, Owner Owner);
            public sealed record Big(string Title, Clearable<long> Size);
            public sealed record Numbered(string Title, IReadOnlyList<int> Numbers);
            public sealed record MapNonNull([property: McpConfiguredMap] ConfiguredFieldMap Fields);
            public sealed record MapWrong([property: McpConfiguredMap] string? Fields);
            public sealed record MapProse([property: McpConfiguredMap, ApiParam("x")] ConfiguredFieldMap? Fields);
            public sealed record Loose([property: ApiParam("v", MaxLength = 3)] string Title);
            public sealed record Silent([property: ApiParam("")] string Title);
            public sealed record MapThenOwned([property: McpConfiguredMap] ConfiguredFieldMap Fields, Owner Owner);
            public sealed record OwnedThenMap(Owner Owner, [property: McpConfiguredMap] ConfiguredFieldMap Fields);
            public sealed record LooseThenOwned([property: ApiParam("v", MaxLength = 3)] string Title, Owner Owner);
            public sealed record Twice(string Id, string id);

            [ApiController]
            public sealed class Tools
            {
                /*attributes*/
                [McpTool("t.run", Description = "d", Mask = "m", View = typeof(ThingView)/*named*/)]
                public Task<Outcome<Thing>> Run(/*parameters*/) => throw new NotImplementedException();
            }

            [McpToolHost]
            public partial class Host : McpHost;
        }
        """;

    private static readonly (string Parameters, string Named)[] Bound =
    [
        ("Guid id, Scalars body", ""), ("Scalars body, Guid after", ""), ("States body", ""), ("Sets body", ""),
        ("Sets? body", ""), ("Marked body", ""), ("Ruled body", ""), ("Oblivious body", ""), ("Small body", ""),
        ("Maps body", ""), ("Maps? body", ""), ("Twice body", ""),
        ("[CurrentUser] Guid u, Marked body, CancellationToken ct, [CurrentPat] McpCaller c", ""),
        ("string key, States states, [CurrentPat] SessionPat pat, Ruled ruled, CancellationToken ct", ""),
        ("Ruled ruled, Marked marked, Guid last", ""), ("Sets sets, Ruled ruled", ""),
        ("Marked body",
            "Arguments = new[] { \"body.A = a | aa\", \"body.B = b1 | b2\", \"body.C = cee\", \"body.D = dee\", \"body.J = j1 | j2\" }"),
        ("Sets body", "Arguments = new[] { \"body.Tags = keywords\", \"body.Ids = gids\", \"body.Lines = rows\" }"),
        ("Ruled body",
            "Arguments = new[] { \"body.Title = title | heading\", \"body.Tags = keywords\" }, "
            + "AliasHints = new[] { \"heading = older\" }, RequiredGroups = new[] { \"title | heading\" }, "
            + "Required = new[] { \"mail\" }"),
        ("Scalars body", "Required = new[] { \"maybe\", \"since\" }, Malformed = new[] { \"body.Id = bad id\", "
            + "\"body.MaybeId = bad maybe\", \"body.Count = bad count\" }"),
        ("IReadOnlyList<string> tags, IReadOnlyList<Line>? lines, List<Guid> ids", ""),
        ("[ApiParam(\"the owner\")] Clearable<Guid> owner, [ApiParam(\"q\")] StrictNumeric<int> quota", ""),
        ("Guid id, string? name", "Arguments = new[] { \"id = key | ref\" }, Required = new[] { \"name\" }"),
        ("Guid? maybe, Guid id", "Malformed = new[] { \"maybe = bad maybe\", \"id = bad id\" }"),
        ("Scalars body", "Malformed = new[] { \"body.MaybeId = bad maybe\" }"),
        ("Guid id, Guid? maybe, string? text, int? some, double? weight, bool? tri, DateTime? since", ""),
        ("States body", "Required = new[] { \"keeper\", \"rank\", \"quota\", \"share\" }"),
        ("Sets body", "Required = new[] { \"tags\", \"labels\", \"ids\", \"others\", \"lines\" }"),
        ("Maps body", "Required = new[] { \"fields\", \"plain\" }"),
        ("DateTime? since, [ApiParam(\"k\")] Clearable<int> rank", "Required = new[] { \"since\", \"rank\" }"),
        ("Scalars body", "Arguments = new[] { \"body.MaybeId = maybe | either\" }, "
            + "RequiredGroups = new[] { \"maybe | either\" }"),
        ("IReadOnlyList<string?> holes, List<Line?> rows, List<Guid>? ids, IReadOnlyList<Guid> others", ""),
        ("JsonLiteValue? payload, JsonLiteValue raw", ""),
        ("Guid id, Marked body", "Arguments = new[] { \"id = a | a\" }"),
        ("Guid id, Sets sets, Small small", "Arguments = new[] { \"id = tags\", \"small.A = lines\" }"),
        ("string name, Scalars body", ""),
        ("Uri address, Ruled body", ""), ("Uri address, IReadOnlyList<Line> rows, Marked body", ""),
    ];

    private static readonly (string Parameters, string Named)[] Refused =
    [
        ("[CurrentUser][CurrentPat] Guid both", ""), ("[CurrentUser] string u", ""), ("[CurrentPat] int p", ""),
        ("CancellationToken a, CancellationToken b", ""), ("HttpContext context", ""), ("Uri address", ""),
        ("Clearable<long> big", ""), ("Clearable<Guid>? maybe", ""), ("StrictNumeric<long> big", ""),
        ("List<int> numbers", ""), ("Owner owner", ""), ("Owned body", ""), ("Big body", ""), ("Numbered body", ""),
        ("MapNonNull body", ""), ("MapWrong body", ""), ("MapProse body", ""), ("Loose body", ""),
        ("Silent body", ""), ("MapThenOwned body", ""), ("OwnedThenMap body", ""), ("LooseThenOwned body", ""),
        ("IReadOnlyList<Owned> rows", ""), ("[ApiParam(\"{Missing}\")] string s", ""),
        ("[ApiParam(\"{Missing}\")] string s, Uri address", ""),
        ("Uri address, [ApiParam(\"{Missing}\")] string s", ""),
        ("string a, Uri address", "AliasHints = new[] { \"a = only spelling\" }"),
        ("Uri address, string a", "AliasHints = new[] { \"a = only spelling\" }"),
        ("string a, Owned body", "Required = new[] { \"a\" }"), ("[CurrentUser] string u, Uri address", ""),
        ("Uri address, [CurrentUser] string u", ""), ("[CurrentPat] int p, Owned body", ""),
        ("Owned body, CancellationToken a, CancellationToken b", ""),
        ("CancellationToken a, CancellationToken b, Owned body", ""), ("Guid id, Uri x", "Malformed = new[] { \"id = b\" }"),
    ];

    private static readonly (string Name, string Key, string Value, string Named)[] Variants =
    [
        ("default", "", "", ""),
        ("list", "build_property.ApiLiteValidationErrors", "list", ""),
        ("publish", "build_property.ApiLitePublishValidation", "true", ""),
        ("stj", "build_property.ApiLiteJson", "stj", ", Serialized = typeof(Context)"),
        ("oblivious", "", "", ""),
    ];

    [Theory]
    [InlineData("default")]
    [InlineData("list")]
    [InlineData("publish")]
    [InlineData("stj")]
    [InlineData("oblivious")]
    public void Record(string variant)
    {
        var chosen = Variants.Single(v => v.Name == variant);
        var properties = chosen.Key.Length == 0
            ? BuildProperties.None
            : new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal) { [chosen.Key] = chosen.Value });

        var tally = Bound.Concat(Refused)
            .Select(item => Told(variant, item.Parameters, One(item.Parameters, item.Named + chosen.Named, "", properties, variant == "oblivious")))
            .Concat([One(
                "[ApiParam(\"l\", Minimum = 1)] int? limit, [ApiParam(\"q\", MaxLength = 3)] string q", chosen.Named,
                "[Get(\"find\")]", properties, variant == "oblivious")])
            .ToArray();

        Console.WriteLine($"QACORPUS variant={variant} cases={tally.Length} wrappers={tally.Count(t => t.Chars > 0)} "
            + $"chars={tally.Sum(t => t.Chars)} refused={tally.Count(t => t.Diagnostics > 0)} "
            + $"crashed={tally.Count(t => t.Crashed)}");
    }

    private static (int Chars, int Diagnostics, bool Crashed) Told(
        string variant, string parameters, (int Chars, int Diagnostics, bool Crashed) one)
    {
        if (variant == "default")
            Console.WriteLine($"QACORPUS case chars={one.Chars} diagnostics={one.Diagnostics} ({parameters})");
        return one;
    }

    private static (int Chars, int Diagnostics, bool Crashed) One(
        string parameters, string named, string attributes, BuildProperties properties, bool oblivious = false)
    {
        var arguments = named.Length == 0 ? "" : ", " + named.TrimStart(',', ' ');
        var source = Source.Replace("/*attributes*/", attributes, StringComparison.Ordinal)
            .Replace("/*named*/", arguments, StringComparison.Ordinal)
            .Replace("/*parameters*/", parameters, StringComparison.Ordinal);
        if (oblivious) source = source.Replace("#nullable enable", "#nullable disable", StringComparison.Ordinal);
        var compilation = GeneratorCompileHarness.Compile(
            "McpCorpus", source, McpGoldenReferences.All(), uniqueName: false);
        var run = GeneratorCompileHarness.Run(
            compilation, properties, new McpToolGenerator(), new ValidationGenerator(), new JsonCodecGenerator(),
            new SeenMembersGenerator());
        var tools = run.Result.Results[0];
        var chars = tools.Exception is null
            ? tools.GeneratedSources.Where(s => s.HintName == "ApiLite.McpTools.g.cs")
                .Sum(s => s.SourceText.Length)
            : 0;
        return (chars, run.Diagnostics.Length, run.Result.Results.Any(r => r.Exception is not null));
    }
}
