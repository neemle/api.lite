using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-50: APILITE030 (a rule the generators saw but could not emit a validator for) and APILITE031 (a member the
// generators never saw) compose. One body is both: generic, with a visible [Required] rule, and extended by a peer
// generator. The real generators of the package (ApiGenerator, ValidationGenerator, SeenMembersGenerator) and the one
// shared peer double (PeerTestDoubles) run in one driver; the real PeerAddedMemberAnalyzer reads the manifest the real
// SeenMembersGenerator wrote. The two reports are disjoint: one 030 at the body parameter, one 031 at the source
// declaration of the type, each a Warning, neither twice.
[Trait("Layer", "Unit")]
public sealed class UncheckedAndPeerBodyTests
{
    private const string Unchecked = "APILITE030";
    private const string PeerAdded = "APILITE031";
    private const string SourcePath = "/proj/Probe.cs";
    private const string BodyType = "Probe.Payload`1";

    private const string Source = """
        using System;
        using System.Text.Json;
        using System.Text.Json.Serialization;
        using System.Text.Json.Serialization.Metadata;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Probe;

        public sealed record Anchor([property: Required] Guid AnchorId);

        public sealed partial record Payload<T>([property: Required] string Name, T Id);

        public sealed class ProbeJson : JsonSerializerContext
        {
            public ProbeJson() : base(null) { }

            public static ProbeJson Default { get; } = new();

            protected override JsonSerializerOptions? GeneratedSerializerOptions => null;

            public override JsonTypeInfo? GetTypeInfo(Type type) => null;

            public JsonTypeInfo<Payload<Guid>> Member => throw new NotSupportedException();
        }

        [ApiController("probe")]
        public sealed class ProbeController
        {
            [Post("")]
            public Task<IResult> Create(
                Payload<Guid> body) =>
                Task.FromResult<IResult>(Results.NoContent());
        }
        """;

    // What a peer generator adds to the generic body, after the ApiLite generators have read it.
    private const string PeerText =
        "namespace Probe { public sealed partial record Payload<T> { public int PeerAdded { get; set; } } }";

    private static MetadataReference[] References() =>
        GeneratorCompileHarness.PlatformReferencesWith(
            [typeof(ApiControllerAttribute).Assembly.Location, typeof(UncheckedAndPeerBodyTests).Assembly.Location]);

    private static GeneratorCompileHarness.Outcome Drive()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "UncheckedAndPeer",
            [GeneratorCompileHarness.Parse(Source, null, SourcePath)],
            References());
        var outcome = GeneratorCompileHarness.Run(
            compilation,
            BuildProperties.None,
            new ApiGenerator(),
            new ValidationGenerator(),
            new SeenMembersGenerator(),
            new PeerTestDoubles.TextGenerator(PeerText));
        Assert.All(outcome.Result.Results, r => Assert.Null(r.Exception));
        return outcome;
    }

    private static int BodyLine(Compilation output) =>
        output.SyntaxTrees.First(t => t.FilePath == SourcePath).ToString()
            .Split('\n').Select((line, i) => (line, i)).Single(x => x.line.Contains(" body)")).i;

    // The members the manifest says the generators saw for the type, null when it has no entry.
    private static string[]? Seen(Compilation output, string type) =>
        PeerAddedMemberAnalyzerTests.Seen(output, type)?.Split(',');

    [Fact(DisplayName = "a generic body with a rule and a peer-added member gets one APILITE030 and one APILITE031")]
    public void The_two_warnings_are_disjoint_on_one_body()
    {
        var outcome = Drive();
        var problems = new List<string>();

        // The 030 side: the generators' own diagnostics, as the compiler reports them.
        var unchecked030 = outcome.Diagnostics.Where(d => d.Id == Unchecked && !d.IsSuppressed).ToArray();
        if (unchecked030.Length != 1)
            problems.Add($"APILITE030 reported {unchecked030.Length} time(s), expected exactly one: "
                + string.Join(" | ", unchecked030.Select(d => d.GetMessage())));
        if (outcome.Diagnostics.Any(d => d.Id == PeerAdded))
            problems.Add("a generator reported APILITE031: only the analyzer may");
        foreach (var report in unchecked030)
        {
            if (report.Severity != DiagnosticSeverity.Warning) problems.Add("APILITE030 is not a Warning");
            if (report.Location.SourceTree?.FilePath != SourcePath
                || report.Location.GetLineSpan().StartLinePosition.Line != BodyLine(outcome.Output))
                problems.Add("APILITE030 is not at the body parameter: " + report.Location.GetLineSpan());
            var message = report.GetMessage();
            if (!message.Contains("has type 'Probe.Payload<System.Guid>'", StringComparison.Ordinal)
                || !message.Contains("because it is generic", StringComparison.Ordinal))
                problems.Add("APILITE030 does not name the generic body: " + message);
            if (message.Contains("PeerAdded", StringComparison.Ordinal))
                problems.Add("APILITE030 names the peer-added member: it is not a rule the generators saw: " + message);
        }

        // The 031 side: the real analyzer over the real manifest of the same driver run.
        var seen = Seen(outcome.Output, BodyType);
        if (seen is null || !seen.Contains("Name") || !seen.Contains("Id") || seen.Contains("PeerAdded"))
            problems.Add("the manifest does not hold the members the generators saw (and only those) for "
                + BodyType + ": " + (seen is null ? "no entry" : string.Join(",", seen)));
        var peer031 = PeerTestDoubles.Analyze(outcome.Output, new PeerAddedMemberAnalyzer());
        var added = peer031.Where(d => d.Id == PeerAdded).ToArray();
        if (peer031.Any(d => d.Id != PeerAdded))
            problems.Add("the analyzer reported another id: " + string.Join(",", peer031.Select(d => d.Id)));
        if (added.Length != 1)
            problems.Add($"APILITE031 reported {added.Length} time(s), expected exactly one");
        foreach (var report in added)
        {
            if (report.Severity != DiagnosticSeverity.Warning) problems.Add("APILITE031 is not a Warning");
            var tree = report.Location.SourceTree;
            if (tree?.FilePath != SourcePath
                || tree.GetText().ToString(report.Location.SourceSpan) != "Payload")
                problems.Add("APILITE031 is not at the source declaration of Payload: "
                    + report.Location.GetLineSpan());
            var message = report.GetMessage();
            if (!message.StartsWith("Probe.Payload<T> has public property PeerAdded that", StringComparison.Ordinal))
                problems.Add("APILITE031 does not name exactly the peer-added member: " + message);
            if (message.Contains("Body parameter", StringComparison.Ordinal))
                problems.Add("APILITE031 reads like the 030 text: " + message);
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact(DisplayName = "without the peer the same body gets its APILITE030 and no APILITE031")]
    public void Without_the_peer_only_the_030_remains()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "UncheckedNoPeer",
            [GeneratorCompileHarness.Parse(Source, null, SourcePath)],
            References());
        var outcome = GeneratorCompileHarness.Run(
            compilation, BuildProperties.None, new ApiGenerator(), new ValidationGenerator(),
            new SeenMembersGenerator());

        Assert.Single(outcome.Diagnostics, d => d.Id == Unchecked && !d.IsSuppressed);
        Assert.Empty(PeerTestDoubles.Analyze(outcome.Output, new PeerAddedMemberAnalyzer()));
    }
}
