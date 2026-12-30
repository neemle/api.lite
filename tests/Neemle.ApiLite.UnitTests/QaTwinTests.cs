using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// THROWAWAY (APIL-221 QA delta): each case is built twice, once with a constant or type supplied by another source
// generator ("peer") and once with the same text written as a source file ("twin"). Both final programs are the same,
// so ApiLite output that differs with no error was lost in silence. A case with no peer text is built once ("plain").
// Nothing is asserted: the lines are compared between the base generator and the head generator.
public sealed class QaTwinTests
{
    private sealed class Peer(string text) : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(context.CompilationProvider, (spc, _) => spc.AddSource("Peer.g.cs", text));
    }

    private sealed record Case(
        string Id, string Source, string PeerText = "", string Props = "", string Library = "");

    private const string Head = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        using System.Text.Json;
        using System.Text.Json.Serialization;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;
        using Neemle.JsonLite;

        namespace Wire
        {
            public sealed record Row(int A);
            public static class RowView { public static string Render(Row row) => ""; }
            public static class Own { public const string Text = "own"; }
            [McpToolHost] public partial class Host : McpHost;

        """;

    private const string Tool = "McpTool(\"t.run\", Description = \"d\", Mask = \"m\", View = typeof(RowView)";

    private const string Texts = """
        namespace Wire
        {
            public static class PeerTexts
            {
                public const string A = "a"; public const string Gone = "gone"; public const int N = 3;
                public const int One = 1;
            }
        }
        """;

    private const string Converter = """
        namespace Wire
        {
            public sealed class PeerConverter : System.Text.Json.Serialization.JsonConverter<Money>
            {
                public override Money Read(ref System.Text.Json.Utf8JsonReader r, System.Type t,
                    System.Text.Json.JsonSerializerOptions o) => new(r.GetDecimal());
                public override void Write(System.Text.Json.Utf8JsonWriter w, Money v,
                    System.Text.Json.JsonSerializerOptions o) => w.WriteNumberValue(v.V);
            }
        }
        """;

    private const string Library = """
        namespace RefLib
        {
            public static class Limits { public const int N = 4; public const string Route = "far"; }
            public enum Color { Red, Green }
        }
        """;

    private static string Wrap(string body) => Head + body + "\n}\n";

    private static string Put(string types) => Wrap(types + """

        [ApiController] public sealed class Things
        {
            [Post("x")] public Task<Outcome<Row>> Put(Put put) => throw new NotImplementedException();
        }
        public sealed class Tools
        {
        """ + "[" + Tool + ")] public Task<Outcome<Row>> Put(Put put) => throw new NotImplementedException(); }");

    private static string Query(string types, string parameter, string route = "\"g\"") => Wrap(types + """

        [ApiController] public sealed class Things
        {
        """ + "[Get(" + route + "), " + Tool + ")] public Task<Outcome<Row>> Read(" + parameter
        + ") => throw new NotImplementedException(); }");

    private static string Only(string attribute, string parameters, string body) => Wrap(
        "public sealed class Tools { [" + attribute + "] public Task<Outcome<Row>> Run(" + parameters + ") " + body
        + " }");

    private const string Throws = "=> throw new NotImplementedException();";

    private const string Money = "public sealed record Money(decimal V); ";

    private const string Context = """
        public partial class Ctx : JsonSerializerContext
        {
            public Ctx() : base(null) { }
            protected override JsonSerializerOptions? GeneratedSerializerOptions => null;
            public override System.Text.Json.Serialization.Metadata.JsonTypeInfo? GetTypeInfo(Type type) => null;
        }
        """;

    private static string Rest(string types) => Wrap(types + """

        [ApiController] public sealed class Things
        {
            [Post("x")] public Task<Outcome<Row>> Put(Put put) => throw new NotImplementedException();
        }
        """);

    private static IEnumerable<Case> Cases()
    {
        foreach (var (id, declared) in new[] { ("refusal3-reached", "gone"), ("refusal3-unreached", "nothing") })
            yield return new(id, Wrap("public sealed class Tools { [" + Tool + ", PublishedRefusals = new[] { \""
                + declared + "\" })] public async Task<Outcome<Row>> Run(Guid id) { await Task.Yield(); "
                + "return Outcome<Row>.NotFound(PeerTexts.Gone); } }"), Texts);
        foreach (var item in First()) yield return item;
        foreach (var item in Moved()) yield return item;
    }

    private const string PeerP = "namespace Wire { public static class PeerP { public const string A = \"a\"; "
        + "public const int N = 3; public const double D = 3; public const bool B = true; } "
        + "public enum PeerKind { One } public static class PeerLimits { public const int Max = 3; } }";

    private static readonly (string Id, string Declared, string Type)[] Args =
    [
        ("values-typed", "\"k\", Values = new string[] { PeerP.A }", "string"),
        ("maxlength", "\"k\", MaxLength = PeerP.N", "string"), ("minlength", "\"k\", MinLength = PeerP.N", "string"),
        ("minimum", "\"k\", Minimum = PeerP.N", "int"), ("maximum", "\"k\", Maximum = PeerP.D", "double"),
        ("format", "\"k\", Format = PeerP.A", "string"), ("single", "\"k\", Single = PeerP.B", "IReadOnlyList<string>"),
        ("valuesfrom", "\"k\", ValuesFrom = typeof(PeerKind)", "string"),
        ("numbersfrom", "\"k\", NumbersFrom = typeof(PeerLimits)", "string"),
        ("description-const", "Mine.D, MinLength = 1", "string"), ("description-type", "PeerP.A, MinLength = 1", "string"),
        ("values", "\"k\", Values = new[] { PeerP.A }", "string"),
        ("values-mixed", "\"k\", Values = new[] { \"b\", PeerP.A }", "string"),
        ("values-collection", "\"k\", Values = [PeerP.A]", "string"),
    ];

    private const string MineD = "public static class Mine { public const string D = PeerP.A; } ";

    private static IEnumerable<Case> Moved()
    {
        foreach (var (id, declared, type) in Args)
        {
            var on = "[ApiParam(" + declared + ")] " + type + " kind";
            var member = MineD + "public sealed record Put([property: ApiParam(" + declared + ")] " + type + " Tag);";
            yield return new("p-rest-tool-" + id, Query(MineD, on), PeerP);
            yield return new("p-tool-only-" + id, Only(Tool + ")", on, Throws).Replace(
                "public sealed class Tools", MineD + "public sealed class Tools", StringComparison.Ordinal), PeerP);
            yield return new("p-body-" + id, Put(member), PeerP);
            yield return new("p-tool-body-" + id, Only(Tool + ")", "Put put", Throws).Replace(
                "public sealed class Tools", member + "public sealed class Tools", StringComparison.Ordinal), PeerP);
        }

        const string Named = "[ApiParam(\"k\", Values = new[] { PeerP.A })] ";
        const string Body = "public sealed record Put([property: ApiParam(\"t\", Values = new[] { PeerP.A })] string Tag); ";
        var forms = new (string Id, string Types, string Parameters)[]
        {
            ("after-refused", "", "Uri address, " + Named + "string kind"), ("on-refused", "", Named + "Uri address"),
            ("on-user", "", "[CurrentUser] " + Named + "Guid user"),
            ("on-pat", "", "[CurrentPat] " + Named + "McpCaller pat, string a"),
            ("on-token", "", Named + "CancellationToken abort"), ("on-body", Body, Named + "Put put"),
            ("member-after-refused", "public sealed record Put(Uri Address, [property: ApiParam(\"t\", "
                + "Values = new[] { PeerP.A })] string Tag); ", "Put put"),
            ("twice", Body, Named + "string tag, Put put"),
            ("second-of-two", "", "string first, " + Named + "string kind, " + Named + "string other"),
        };
        foreach (var (id, types, parameters) in forms)
        {
            var hosted = Only(Tool + ")", parameters, Throws).Replace(
                "public sealed class Tools", types + "public sealed class Tools", StringComparison.Ordinal);
            yield return new("form-" + id, hosted, PeerP);
            yield return new("form-nohost-" + id, hosted.Replace(
                "[McpToolHost] public partial class Host : McpHost;", "", StringComparison.Ordinal), PeerP);
        }
    }

    private static IEnumerable<Case> First()
    {
        // The places DEV listed as read and not tested.
        yield return new("kinds", McpGoldenSource.Text.Replace(
                "public const string Parcel = \"parcel\";",
                "public const string Parcel = global::Golden.PeerKinds.Parcel;", StringComparison.Ordinal),
            "namespace Golden { public static class PeerKinds { public const string Parcel = \"parcel\"; } }");
        yield return new("default-string",
            Put("public sealed record Put(string Name = PeerTexts.A, string Other = \"b\");"), Texts);
        yield return new("default-int", Put("public sealed record Put(int N = PeerTexts.N, string Tag = \"t\");"), Texts);
        yield return new("default-own-const", Put(
            "public static class Mine { public const string D = PeerTexts.A; } "
            + "public sealed record Put(string Name = Mine.D);"), Texts);
        yield return new("default-class-ctor", Put(
            "public sealed class Put { public Put(string name = PeerTexts.A) { Name = name; } "
            + "public string Name { get; } }"), Texts);
        yield return new("initializer", Put(
            "public sealed class Put { public string Name { get; set; } = PeerTexts.A; }"), Texts);
        yield return new("ctor-assigns", Put(
            "public sealed class Put { public Put() { Name = PeerTexts.A; } public string Name { get; set; } }"), Texts);
        foreach (var (id, declared) in new[] { ("refusal-reached", "gone"), ("refusal-unreached", "nothing") })
            yield return new(id, Only(
                Tool + ", PublishedRefusals = new[] { \"" + declared + "\" })", "Guid id",
                "=> Task.FromResult(Outcome<Row>.NotFound(PeerTexts.Gone));"), Texts);
        foreach (var (id, stated) in new[] { ("schemaconst-agrees", "a"), ("schemaconst-disagrees", "x") })
            yield return new(id, Put(
                "public sealed record Put(string Tag); public sealed class Frag { [McpSchemaConst(\"" + stated
                + "\")] public string K => PeerTexts.A; }"), Texts);
        const string Color = "public enum Color { Red = PeerTexts.N, Green, Blue = 10 } ";
        yield return new("enum-body", Put(Color + "public sealed record Put(Color C);"), Texts);
        yield return new("enum-body-string-style", Put(Color + "public sealed record Put(Color C);"), Texts,
            "JsonLiteEnumStyle=String");
        yield return new("enum-body-converter", Put(
            "[JsonConverter(typeof(JsonStringEnumConverter<Color>))] " + Color
            + "public sealed record Put(Color C);"), Texts);
        yield return new("enum-oneof", Put(Color + "public sealed record Put([property: OneOf(typeof(Color))] string C);"),
            Texts);
        yield return new("enum-valuesfrom",
            Query(Color, "[ApiParam(\"k {values}\", ValuesFrom = typeof(Color))] string kind"), Texts);
        yield return new("enum-valuesfrom-alias", Query(
                "public enum Shade { Red = 1, Crimson = PeerTexts.One } ",
                "[ApiParam(\"k {values}\", ValuesFrom = typeof(Shade))] string kind"), Texts);
        yield return new("numbersfrom", Query(
                "public static class Limits { public const int Max = PeerTexts.N; } ",
                "[ApiParam(\"at most {Max}\", NumbersFrom = typeof(Limits))] string kind"), Texts);

        // Attributes the generators read because a build property names them.
        yield return new("configured-name", Put(
                "public sealed class WireNameAttribute(string name) : Attribute { public string Name => name; } "
                + "public sealed record Put([property: WireName(PeerTexts.A)] string Tag);"), Texts,
            "JsonLiteNameAttributes=Wire.WireNameAttribute");
        yield return new("configured-ignore", Put(
                "public enum Hiding { Never, Always } public sealed class HideAttribute : Attribute "
                + "{ public Hiding Condition { get; set; } } "
                + "public sealed record Put([property: Hide(Condition = PeerHide.Value)] string Tag, string Other);"),
            "namespace Wire { public static class PeerHide { public const Hiding Value = Hiding.Always; } }",
            "JsonLiteIgnoreAttributes=Wire.HideAttribute");

        // Types another generator writes, named by a serializer attribute.
        yield return new("peer-converter-unused", Put(
            "[JsonConverter(typeof(PeerConverter))] " + Money + "public sealed record Put(string Tag);"), Converter);
        yield return new("peer-converter-type-in-body", Put(
            "[JsonConverter(typeof(PeerConverter))] " + Money + "public sealed record Put(Money Price);"), Converter);
        yield return new("peer-converter-member", Put(
            Money + "public sealed record Put([property: JsonConverter(typeof(PeerConverter))] Money Price);"),
            Converter);
        yield return new("peer-converter-nested", Put(
                "[JsonConverter(typeof(Money.Made))] public sealed partial record Money(decimal V); "
                + "public sealed record Put(string Tag);"),
            "namespace Wire { public sealed partial record Money { public sealed class Made "
            + ": System.Text.Json.Serialization.JsonConverter<Money> { "
            + "public override Money Read(ref System.Text.Json.Utf8JsonReader r, System.Type t, "
            + "System.Text.Json.JsonSerializerOptions o) => new(r.GetDecimal()); "
            + "public override void Write(System.Text.Json.Utf8JsonWriter w, Money v, "
            + "System.Text.Json.JsonSerializerOptions o) => w.WriteNumberValue(v.V); } } }");
        yield return new("peer-serializable", Put(
                "[JsonSerializable(typeof(PeerDto))] " + Context + " public sealed record Put(string Tag);"),
            "namespace Wire { public sealed record PeerDto(int A); }");
        yield return new("peer-serializable-array", Put(
                "[JsonSerializable(typeof(PeerDto[]))] " + Context + " public sealed record Put(string Tag);"),
            "namespace Wire { public sealed record PeerDto(int A); }");
        yield return new("peer-derived-type", Put(
                "[JsonDerivedType(typeof(PeerSub), \"s\")] public record Shape; public sealed record Put(string Tag);"),
            "namespace Wire { public sealed record PeerSub : Shape; }");

        // nameof of what another generator writes, which the compiler reads from the text alone.
        yield return new("nameof-errormessage", Put(
            "public sealed record Put([property: MaxLength(3, ErrorMessage = nameof(PeerTexts.A))] string Tag);"),
            Texts);
        yield return new("nameof-oneof",
            Put("public sealed record Put([property: OneOf(nameof(PeerTexts), \"b\")] string Tag);"), Texts);
        yield return new("nameof-jsonname",
            Put("public sealed record Put([property: JsonPropertyName(nameof(PeerTexts.A))] string Tag);"), Texts);
        yield return new("nameof-const", Put(
            "public static class Mine { public const string K = nameof(PeerTexts); } "
            + "public sealed record Put([property: OneOf(Mine.K)] string Tag);"), Texts);
        yield return new("nameof-description", Only(
            "McpTool(\"t.run\", Description = nameof(PeerTexts), Mask = \"m\", View = typeof(RowView))", "Guid id",
            Throws), Texts);
        yield return new("nameof-route", Query("", "string kind", "nameof(PeerTexts)"), Texts);
        yield return new("nameof-param-prose", Query("", "[ApiParam(nameof(PeerTexts))] string kind"), Texts);
        yield return new("nameof-member-prose",
            Put("public sealed record Put([property: ApiParam(nameof(PeerTexts))] string Tag);"), Texts);
        yield return new("interface-member", Put(
            "public interface IThing { [ApiParam(\"t\", Values = new[] { PeerTexts.A })] string Tag { get; } } "
            + "public sealed record Put(string Tag);"), Texts);

        // No peer at all: forms the compiler accepts, so any new report here is a host that fails now.
        yield return new("paren-typeof-view",
            Only("McpTool(\"t.run\", Description = \"d\", Mask = \"m\", View = (typeof(RowView)))", "Guid id", Throws));
        yield return new("paren-array-oneof",
            Put("public sealed record Put([property: OneOf((new[] { \"a\" }))] string Tag);"));
        yield return new("paren-array-values", Query("", "[ApiParam(\"k\", Values = (new[] { \"a\" }))] string kind"));
        yield return new("paren-typeof-oneof", Put(
            "public enum Color { Red, Green } public sealed record Put([property: OneOf((typeof(Color)))] string C);"));
        yield return new("paren-typeof-converter", Put(
            "[JsonConverter((typeof(JsonStringEnumConverter)))] public enum Color { Red } "
            + "public sealed record Put(Color C);"));
        yield return new("paren-typeof-serializable",
            Put("[JsonSerializable((typeof(Row)))] " + Context + " public sealed record Put(string Tag);"));
        yield return new("paren-typeof-derived", Put(
            "[JsonDerivedType((typeof(Sub)), \"s\")] public record Shape; public sealed record Sub : Shape; "
            + "public sealed record Put(string Tag);"));
        yield return new("event-default-type", Wrap("[McpEvent(\"e\", Arguments = default(Type))] "
            + "public sealed record E(int A);"));
        yield return new("event-default", Wrap("[McpEvent(\"e\", Arguments = default)] public sealed record E(int A);"));
        yield return new("event-null-cast", Wrap(
            "[McpEvent(\"e\", Arguments = (Type?)null)] public sealed record E(int A);"));
        yield return new("referenced-constants", Query(
                "public sealed record B([property: MaxLength(RefLib.Limits.N)] string T, "
                + "[property: OneOf(typeof(RefLib.Color))] string C); ",
                "[ApiParam(\"k {values}\", ValuesFrom = typeof(RefLib.Color))] string kind", "RefLib.Limits.Route"),
            Library: Library);
        yield return new("constant-forms", Put(
            "public sealed record Put([property: MaxLength(checked(1 + 2)), MinLength(sizeof(byte))] string A, "
            + "[property: Maximum(int.MaxValue)] int B, [property: OneOf($\"{Own.Text}x\", \"b\" + Own.Text)] string C, "
            + "[property: Minimum(default(int))] int D, [property: Maximum((short)3)] int E, "
            + "[property: MaxLength('a' + 1)] string F, [property: OneOf([Own.Text, nameof(Row)])] string G, "
            + "[property: Minimum(-(1 << 2))] int H, [property: OneOf(new[] { (Own.Text) })] string I, "
            + "[property: OneOf(new[] { \"a\" }!)] string J);"));

        // Source that does not compile: no generator may throw.
        var broken = new[]
        {
            "[Unknown(Own.Text)] public sealed class C;", "[System.String(Own.Text)] public sealed class C;",
            "[System(Own.Text)] public sealed class C;", "[IDisposable(Own.Text)] public sealed class C;",
            "[Attribute(Own.Text)] public sealed class C;",
            "public sealed class C<T> { [T(Own.Text)] public void M() { } }",
            "public sealed class C { public void M() { [Get(Own.Text)] int x = 0; } }",
            "public sealed class C { [return: MaxLength(Own.Text)] public int M() => 0; }",
            "public sealed class C { [JsonPropertyName(undefined)] public int N { get; set; } }",
            "[Get<int>(Own.Text)] public sealed class C;",
        };
        for (var at = 0; at < broken.Length; at++) yield return new("broken-" + at, Wrap(broken[at]));
        yield return new("broken-assembly", Head.Replace("namespace Wire",
            "[assembly: System.Reflection.AssemblyMetadata(value: Wire.Own.Text)]\nnamespace Wire",
            StringComparison.Ordinal) + "}\n");
    }

    private sealed record Built(string Errors, string Compile, string Warnings, string Body, string[] Why);

    [Fact]
    public void Say()
    {
        foreach (var item in Cases())
        {
            if (item.PeerText.Length == 0)
            {
                Tell(item.Id, "plain", Build(item, false));
                continue;
            }

            var peer = Build(item, true);
            var twin = Build(item, false);
            Tell(item.Id, "peer", peer);
            Tell(item.Id, "twin", twin);
            var mine = peer.Body.Split('\n');
            var theirs = twin.Body.Split('\n');
            var lost = theirs.Except(mine).ToArray();
            var gained = mine.Except(theirs).ToArray();
            Console.WriteLine($"QATWIN {item.Id} body={(peer.Body == twin.Body ? "SAME" : "DIFF")} "
                + $"twinOnly={lost.Length} peerOnly={gained.Length}");
            foreach (var line in lost.Take(4)) Console.WriteLine($"QATWIN {item.Id}   twin| {Cut(line, lost, gained)}");
            foreach (var line in gained.Take(4)) Console.WriteLine($"QATWIN {item.Id}   peer| {Cut(line, gained, lost)}");
        }
    }

    // A long line is shown around the first character where it parts from its nearest line on the other side.
    private static string Cut(string line, string[] own, string[] other)
    {
        var same = other.Length == 0
            ? 0
            : other.Max(x => line.Zip(x).TakeWhile(p => p.First == p.Second).Count());
        var from = Math.Max(0, same - 80);
        var text = line.Substring(Math.Min(from, line.Length)).Trim();
        return text.Length > 230 ? text.Substring(0, 230) : text;
    }

    private static void Tell(string id, string side, Built built) =>
        Console.WriteLine($"QATWIN {id} {side}: errors=[{built.Errors}] compile=[{built.Compile}] "
            + $"warn=[{built.Warnings}] chars={built.Body.Length}" + string.Concat(built.Why.Select(x => "\nQATWIN " + id
            + " " + side + " why| " + x)));

    private static void Dump(string name, GeneratorDriverRunResult result, Diagnostic[] failed, string body)
    {
        var all = new StringBuilder();
        foreach (var run in result.Results)
        {
            var from = run.Generator.GetGeneratorType().Name;
            if (run.Exception is { } thrown) all.Append("THROW ").Append(from).Append(' ').Append(thrown.Message).Append('\n');
            if (run.Diagnostics.IsDefault) continue;
            foreach (var told in run.Diagnostics.Select(x => x.ToString()).Order(StringComparer.Ordinal))
                all.Append("TOLD ").Append(from).Append(' ').Append(told).Append('\n');
        }

        foreach (var wrong in failed.Select(x => x.ToString()).Order(StringComparer.Ordinal))
            all.Append("COMPILE ").Append(wrong).Append('\n');
        all.Append(body);
        var directory = Environment.GetEnvironmentVariable("QA_DUMP")!;
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, name + ".txt"),
            Regex.Replace(all.ToString().Replace("\r", "", StringComparison.Ordinal), "[0-9a-fA-F]{32,}", "G"));
    }

    private static string Short(string text) => text.Length > 200 ? text.Substring(0, 200) : text;

    private static Built Build(Case item, bool peer)
    {
        var references = McpGoldenReferences.All().ToList();
        if (item.Library.Length > 0)
            references.Add(GeneratorCompileHarness.ImageReference(GeneratorCompileHarness.Compile(
                "RefLib", item.Library, McpGoldenReferences.All(), uniqueName: false)));
        var trees = new List<SyntaxTree> { GeneratorCompileHarness.Parse(item.Source, null, "Host.cs") };
        if (!peer && item.PeerText.Length > 0)
            trees.Add(GeneratorCompileHarness.Parse(item.PeerText, null, "Twin.cs"));
        var compilation = GeneratorCompileHarness.Compile("Twin", trees, references);
        var values = item.Props.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .ToDictionary(x => "build_property." + x.Split('=')[0], x => x.Split('=')[1], StringComparer.Ordinal);
        var generators = new List<IIncrementalGenerator>
        {
            new McpToolGenerator(), new ValidationGenerator(), new JsonCodecGenerator(), new SeenMembersGenerator(),
            new ApiGenerator(), new OpenApiGenerator(), new RegistrationGenerator(),
        };
        if (peer) generators.Add(new Peer(item.PeerText));

        var driver = GeneratorCompileHarness.NewDriver(new BuildProperties(values), [.. generators])
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        var errors = new List<string>();
        var why = new List<string>();
        var warnings = new List<string>();
        var body = new StringBuilder();
        foreach (var run in driver.GetRunResult().Results)
        {
            var name = run.Generator.GetGeneratorType().Name;
            if (run.Exception is { } failure)
                errors.Add("THROW:" + name + ":" + failure.GetType().Name);
            if (!run.Diagnostics.IsDefault)
                foreach (var told in run.Diagnostics)
                {
                    (told.Severity == DiagnosticSeverity.Error ? errors : warnings).Add(told.Id);
                    if (told.Severity == DiagnosticSeverity.Error && why.Count < 3)
                        why.Add(told.Id + " " + Short(told.GetMessage()));
                }
            if (run.GeneratedSources.IsDefault || name is "Peer") continue;
            foreach (var source in run.GeneratedSources.OrderBy(x => x.HintName, StringComparer.Ordinal))
                body.Append("-- ").Append(source.HintName).Append('\n').Append(source.SourceText).Append('\n');
        }

        var failed = output.GetDiagnostics().Where(x => x.Severity == DiagnosticSeverity.Error).ToArray();
        Dump(item.Id + (peer ? "-peer" : "-twin"), driver.GetRunResult(), failed, body.ToString());
        why.AddRange(failed.Take(2).Select(x => x.Id + " " + Short(x.GetMessage())));
        var broken = failed.Select(x => x.Id);
        return new Built(
            string.Join(",", errors.Order(StringComparer.Ordinal)),
            string.Join(",", broken.Distinct().Order(StringComparer.Ordinal)),
            string.Join(",", warnings.Order(StringComparer.Ordinal)),
            Regex.Replace(body.ToString().Replace("\r", "", StringComparison.Ordinal), "[0-9a-fA-F]{32,}", "G"),
            [.. why]);
    }
}
