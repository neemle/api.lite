using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// THROWAWAY (APIL-221 QA): shapes of input the DEV comparison did not hold. Nothing is asserted about the output: it is
// recorded, and the workflow compares the records of the base generator with those of the head one.
public sealed class QaProbeTests
{
    private const string Usings = """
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

        """;

    private const string Types = """
        namespace Qa
        {
            public sealed record Thing(Guid Id);
            public static class ThingView { public static string Render(Thing t) => ""; }
            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public partial class Context : System.Text.Json.Serialization.JsonSerializerContext
            {
                public Context() : base(null) { }
                protected override System.Text.Json.JsonSerializerOptions? GeneratedSerializerOptions => null;
                public override System.Text.Json.Serialization.Metadata.JsonTypeInfo? GetTypeInfo(Type type) => null;
            }
            public sealed class SessionPat { }
            public sealed record Line(string Label, double Amount);
            public sealed record Patch(Guid? MaybeId, string Title, int? Count);
            public sealed record Deep(string Name, IReadOnlyList<Deep>? Kids);
            public sealed record Node(List<Node> Kids, string Name);
            public sealed record Wrapper<T>(T Value, IReadOnlyList<T> Many);
            public readonly record struct Small(int A, string? B);
            public sealed record Refusing(Uri Address, IReadOnlyList<Line> Rows);
            public sealed record Late(IReadOnlyList<Line> Rows, Uri Address);
            public sealed record MapFirst([property: McpConfiguredMap] ConfiguredFieldMap? Fields, Guid? Id);
            public sealed record Demands([property: Must] Guid? Id, [property: JsonLiteRequired] Guid? Other,
                IReadOnlyList<Guid> Ids, IReadOnlyList<Guid>? Maybe, IReadOnlyList<string> Names);
            public sealed record Keys(string Id, Guid? Other);
            public sealed record Three(Clearable<Guid> Owner, StrictNumeric<int> Quota);
            public sealed record Maybe<T>(T? Held);
            public sealed record Strict<T>(T Held);
            public sealed record Configured(Maybe<Guid> Owner, Strict<int> Quota);
        }

        """;

    private const string Tools = """
        namespace Qa
        {
            [ApiController]
            public sealed class Tools
            {
                [McpTool("t.run", Description = "d", Mask = "m", View = typeof(ThingView)/*named*/)]
                public Task<Outcome<Thing>> Run(/*parameters*/) => throw new NotImplementedException();
            }
        }

        """;

    private const string Host = """
        namespace App
        {
            [Neemle.ApiLite.McpToolHost]
            public partial class Host : Neemle.ApiLite.McpHost;
        }

        """;

    private const string External = """
        #nullable enable
        namespace Ext
        {
            public sealed record Dto(string Name);
            public enum Kind { One, Two }
            public static class Limits { public const int Max = 4; }
        }
        """;

    private static readonly (string Parameters, string Named)[] Cases =
    [
        ("Guid? id", "Malformed = new[] { \"id = bad\" }"),
        ("System.Nullable<System.Guid> id", "Malformed = new[] { \"id = bad\" }"),
        ("Guid id", "Malformed = new[] { \"id = bad\" }"),
        ("Patch body", "Malformed = new[] { \"body.MaybeId = bad\" }"),
        ("Patch? body", "Malformed = new[] { \"body.MaybeId = bad\" }"),
        ("MapFirst body", ""), ("MapFirst body", "Required = new[] { \"fields\" }"),
        ("MapFirst body", "Required = new[] { \"id\" }"),
        ("MapFirst body", "RequiredGroups = new[] { \"fields | id\" }"),
        ("Demands body", ""), ("Demands body", "Arguments = new[] { \"body.Id = a | b\", \"body.Ids = c\" }"),
        ("Deep body", ""), ("Node body", ""), ("Wrapper<Line> body", ""), ("Wrapper<Guid> body", ""),
        ("Wrapper<List<Line>> body", ""), ("Wrapper<string> body", ""), ("Small s", ""), ("Small? s", ""),
        ("(int A, Line B) t", ""), ("KeyValuePair<string, Line> kv", ""), ("Dictionary<string, Line> d", ""),
        ("Line[] arr", ""), ("params string[] rest", ""), ("ref CancellationToken ct, Line line", ""),
        ("in Guid id, Line line", ""), ("out int n, Line line", ""),
        ("[CurrentUser][CurrentPat] Line both, Patch p", ""), ("[CurrentUser] Line u, Patch p", ""),
        ("[CurrentPat] List<Line> ps, Patch p", ""), ("HttpContext c, Line l", ""), ("List<List<Line>> ll", ""),
        ("IReadOnlyList<Line?>? rows", ""), ("IReadOnlyList<Deep> deep", ""), ("IReadOnlyList<Node> nodes", ""),
        ("IReadOnlyList<Patch> patches", ""), ("IReadOnlyList<Small> smalls", ""), ("List<Small?> smalls", ""),
        ("List<(int a, int b)> t", ""), ("List<KeyValuePair<string, int>> kv", ""), ("List<object> o", ""),
        ("object o", ""), ("dynamic d", ""), ("Clearable<Line> c", ""), ("StrictNumeric<Line> s", ""),
        ("Clearable<Guid?> c", ""), ("Clearable<string> c", ""), ("Clearable<int>? x", ""),
        ("StrictNumeric<int?> x", ""), ("IEnumerable<string> e", ""), ("string[] a", ""), ("List<int?> n", ""),
        ("IReadOnlyList<DateTime> d", ""), ("DateTime d", ""), ("DateTime? d", ""),
        ("IReadOnlyList<JsonLiteValue> v", ""), ("JsonLiteValue? v", ""), ("Refusing body", ""), ("Late body", ""),
        ("Refusing body, Line l, Patch p", ""), ("Uri bad, Line l, Patch p", ""),
        ("CancellationToken a, CancellationToken b, Line l", ""), ("Line l, CancellationToken a, Uri bad", ""),
        ("Three body", ""), ("Configured body", ""), ("Maybe<Guid> owner, Strict<int> quota", ""),
        ("Guid id, Keys body", ""), ("Keys body, Guid id", ""), ("Keys body, string other", ""),
        ("Guid id, Patch body", "Arguments = new[] { \"body.Title = id\" }"),
        ("string a, string b", "Arguments = new[] { \"a = x | y\", \"b = y | x\" }"),
        ("string a, string b", "Arguments = new[] { \"a = x | x\" }"),
        ("string title, Patch body", ""), ("Guid count, Patch body", ""),
        ("[CurrentUser] Guid title, Patch body", ""), ("CancellationToken title, Patch body", ""),
        ("[CurrentPat] McpCaller title, Patch body", ""),
        ("Patch body", "Required = new[] { \"count\", \"maybeId\" }"),
        ("Patch body", "Required = new[] { \"title\" }"),
        ("Guid? id, string? other", "RequiredGroups = new[] { \"id | other\" }"),
        ("Guid? id", "Required = new[] { \"id\" }, Malformed = new[] { \"id = bad\" }"),
        ("Guid? id", "Required = new[] { \"id\" }"),
    ];

    private static readonly (string Parameters, string Named)[] Peer =
    [
        ("PeerDto body", ""), ("PeerDto? body, Line l", ""), ("List<PeerDto> rows", ""), ("PeerDto[] rows", ""),
        ("Line l, PeerDto body, Patch p", ""), ("[CurrentPat] PeerPat pat, Line l", ""),
        ("[ApiParam(\"k\", ValuesFrom = typeof(PeerKind))] string k", ""),
        ("[ApiParam(\"k {values}\", ValuesFrom = typeof(PeerKind))] string k", ""),
        ("[ApiParam(\"n {Max}\", NumbersFrom = typeof(PeerLimits))] int n", ""),
        ("[ApiParam(PeerTexts.D)] string d", ""),
        ("[ApiParam(\"x\", MaxLength = PeerTexts.Max, Minimum = PeerTexts.Min)] string d", ""),
        ("[ApiParam(\"x\", Values = new[] { PeerTexts.A })] string d", ""),
        ("[ApiParam(\"x\", Format = PeerTexts.F, Single = PeerTexts.S)] string d", ""),
        ("Wrapper<PeerDto> body", ""), ("Clearable<PeerDto> c", ""),
    ];

    private static readonly (string Parameters, string Named)[] Missing =
    [
        ("Ext.Dto body", ""), ("Line l, Ext.Dto body", ""), ("List<Ext.Dto> rows", ""), ("Ext.Kind k", ""),
        ("[ApiParam(\"k\", ValuesFrom = typeof(Ext.Kind))] string k", ""),
        ("[ApiParam(\"n {Max}\", NumbersFrom = typeof(Ext.Limits))] int n", ""),
        ("Wrapper<Ext.Dto> body", ""), ("Clearable<Ext.Kind> c", ""),
    ];

    private static readonly (string Name, Dictionary<string, string> Values, string Named)[] Properties =
    [
        ("default", [], ""),
        ("stj", new() { ["build_property.ApiLiteJson"] = "stj" }, ", Serialized = typeof(Context)"),
        ("list", new() { ["build_property.ApiLiteValidationErrors"] = "list" }, ""),
        ("configured", new()
        {
            ["build_property.ApiLiteClearable"] = "Qa.Maybe<T>",
            ["build_property.ApiLiteStrictNumeric"] = "Qa.Strict<T>",
        }, ""),
    ];

    [Fact]
    public void Record()
    {
        var folder = Path.Combine(LibraryTree.Root, ".dev-temp", "qa-probe");
        Directory.CreateDirectory(folder);
        var references = McpGoldenReferences.All();
        var tally = new List<(string Mode, string Text)>();

        void Keep(string mode, string name, CSharpCompilation compilation, Dictionary<string, string> values)
        {
            var text = Told(compilation, new BuildProperties(values));
            File.WriteAllText(Path.Combine(folder, $"{mode}-{name}.txt"), text);
            tally.Add((mode, text));
        }

        CSharpCompilation Make(string name, string source, IEnumerable<MetadataReference> with, bool nullable = true) =>
            GeneratorCompileHarness.Compile(name, source, with, nullable, uniqueName: false);

        static string Fill(string template, string parameters, string named) => template
            .Replace("/*named*/", named.Length == 0 ? "" : ", " + named.TrimStart(',', ' '), StringComparison.Ordinal)
            .Replace("/*parameters*/", parameters, StringComparison.Ordinal);

        var external = GeneratorCompileHarness.ImageReference(Make("QaExt", External, references));

        for (var at = 0; at < Cases.Length; at++)
        {
            var (parameters, named) = Cases[at];
            foreach (var (variant, values, extra) in Properties)
            {
                var tools = Fill(Tools, parameters, named + extra);
                Keep("host-" + variant, at.ToString(), Make("Probe", Usings + Types + tools + Host, references), values);
                if (variant != "default") continue;

                Keep("nohost", at.ToString(), Make("Probe", Usings + Types + tools, references), values);
                var oblivious = (Usings + Types + tools + Host)
                    .Replace("#nullable enable", "#nullable disable", StringComparison.Ordinal);
                Keep("oblivious", at.ToString(), Make("Probe", oblivious, references, false), values);

                var library = Make("ProbeLib", Usings + Types + tools, references);
                using var stream = new MemoryStream();
                var emitted = library.Emit(stream);
                if (!emitted.Success)
                {
                    Console.WriteLine($"QAPROBE library-not-emitted case={at} ({parameters}) "
                        + emitted.Diagnostics.First(x => x.Severity == DiagnosticSeverity.Error).Id);
                    continue;
                }

                Keep("referenced", at.ToString(),
                    Make("ProbeApp", Host, [.. references, MetadataReference.CreateFromImage(stream.ToArray())]),
                    values);
            }
        }

        for (var at = 0; at < Peer.Length; at++)
        {
            var (parameters, named) = Peer[at];
            var tools = Fill(Tools, parameters, named);
            Keep("peer-host", at.ToString(), Make("Probe", Usings + Types + tools + Host, references), []);
            Keep("peer-nohost", at.ToString(), Make("Probe", Usings + Types + tools, references), []);
        }

        for (var at = 0; at < Missing.Length; at++)
        {
            var (parameters, named) = Missing[at];
            using var bytes = new MemoryStream();
            var made = Make("ProbeLib", Usings + Types + Fill(Tools, parameters, named), [.. references, external])
                .Emit(bytes);
            if (!made.Success)
            {
                Console.WriteLine($"QAPROBE missing-not-emitted case={at} ({parameters}) "
                    + made.Diagnostics.First(x => x.Severity == DiagnosticSeverity.Error).Id);
                continue;
            }

            var library = MetadataReference.CreateFromImage(bytes.ToArray());
            Keep("missing-host", at.ToString(), Make("ProbeApp", Host, [.. references, library]), []);
            Keep("missing-nohost", at.ToString(),
                Make("ProbeApp", "public static class Nothing { }", [.. references, library]), []);
        }

        foreach (var mode in tally.GroupBy(x => x.Mode))
            Console.WriteLine($"QAPROBE mode={mode.Key} records={mode.Count()} "
                + $"wrappers={mode.Count(x => x.Text.Contains("-- ApiLite.McpTools.g.cs", StringComparison.Ordinal))} "
                + $"manifests={mode.Count(x => x.Text.Contains("-- ApiLite.SeenMembers.g.cs", StringComparison.Ordinal))} "
                + $"diagnosed={mode.Count(x => x.Text.Contains("\nDIAG ", StringComparison.Ordinal))} "
                + $"exceptions={mode.Count(x => x.Text.Contains("\nEXCEPTION ", StringComparison.Ordinal))} "
                + $"compileErrors={mode.Count(x => x.Text.Contains("\nCOMPILE ", StringComparison.Ordinal))}");
        Console.WriteLine($"QAPROBE total={tally.Count}");
    }

    private static string Told(CSharpCompilation compilation, BuildProperties properties)
    {
        var driver = GeneratorCompileHarness.NewDriver(
                properties, new McpToolGenerator(), new ValidationGenerator(), new JsonCodecGenerator(),
                new SeenMembersGenerator(), new ApiGenerator(), new OpenApiGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        var text = new StringBuilder("\n");
        foreach (var run in driver.GetRunResult().Results)
        {
            text.Append("== ").Append(run.Generator.GetGeneratorType().Name).Append('\n');
            if (run.Exception is { } failure)
                text.Append("EXCEPTION ").Append(failure.GetType().Name).Append(' ').Append(failure.Message).Append('\n');
            if (!run.Diagnostics.IsDefault)
                foreach (var told in run.Diagnostics.Select(x => x.ToString()).Order(StringComparer.Ordinal))
                    text.Append("DIAG ").Append(told).Append('\n');
            if (run.GeneratedSources.IsDefault) continue;
            foreach (var source in run.GeneratedSources.OrderBy(x => x.HintName, StringComparer.Ordinal))
                text.Append("-- ").Append(source.HintName).Append('\n').Append(source.SourceText).Append('\n');
        }

        foreach (var error in output.GetDiagnostics()
                     .Where(x => x.Severity == DiagnosticSeverity.Error)
                     .Select(x => x.ToString()).Order(StringComparer.Ordinal))
            text.Append("COMPILE ").Append(error).Append('\n');
        return Regex.Replace(text.ToString(), "[0-9a-fA-F]{32,}", "G");
    }
}
