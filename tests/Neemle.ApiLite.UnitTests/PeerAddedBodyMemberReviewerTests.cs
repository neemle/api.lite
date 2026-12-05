// Provenance: APIL-48 FULL round 2.
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PeerAddedBodyMemberReviewerTests
{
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

        public sealed partial record Payload<T>(string Name, T Id);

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

    private const string PeerText = """
        namespace Probe
        {
            public sealed partial record Payload<T>
            {
                [Neemle.ApiLite.Validation.Required]
                public string PeerAdded { get; set; } = "";
            }
        }
        """;

    [Fact(DisplayName = "a peer-added rule on a generic body gets one APILITE031 and no APILITE030")]
    public void Peer_added_rule_is_reported_only_by_the_analyzer()
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            [typeof(ApiControllerAttribute).Assembly.Location,
             typeof(PeerAddedBodyMemberReviewerTests).Assembly.Location]);
        var compilation = GeneratorCompileHarness.Compile(
            "PeerAddedBodyMember",
            [GeneratorCompileHarness.Parse(Source, null, SourcePath)],
            references);

        // Expected: the body exists before generators run and has no rule on its properties.
        var before = compilation.GetTypeByMetadataName(BodyType);
        Assert.NotNull(before);
        Assert.DoesNotContain(
            before!.GetMembers().OfType<IPropertySymbol>()
                .SelectMany(p => p.GetAttributes()),
            a => a.AttributeClass?.ToDisplayString()
                == "Neemle.ApiLite.Validation.RequiredAttribute");

        var outcome = GeneratorCompileHarness.Run(
            compilation,
            BuildProperties.None,
            new ApiGenerator(),
            new ValidationGenerator(),
            new SeenMembersGenerator(),
            new PeerTestDoubles.TextGenerator(PeerText));

        // Expected: no generator throws.
        Assert.All(outcome.Result.Results, r => Assert.Null(r.Exception));

        // Expected: the final symbol has exactly one peer-added property with the real rule attribute.
        var after = outcome.Output.GetTypeByMetadataName(BodyType);
        Assert.NotNull(after);
        var peerProperty = Assert.Single(after!.GetMembers("PeerAdded").OfType<IPropertySymbol>());
        Assert.Single(peerProperty.GetAttributes(), a =>
            a.AttributeClass?.ToDisplayString() == "Neemle.ApiLite.Validation.RequiredAttribute");

        // Expected: the manifest contains exactly the two properties visible to the generators.
        Assert.Equal("Id,Name", PeerAddedMemberAnalyzerTests.Seen(outcome.Output, BodyType));

        // Expected: no unsuppressed APILITE030 and no generator-reported APILITE031.
        Assert.DoesNotContain(outcome.Diagnostics, d => d.Id == "APILITE030" && !d.IsSuppressed);
        Assert.DoesNotContain(outcome.Diagnostics, d => d.Id == "APILITE031");

        // Expected: the analyzer reports exactly one diagnostic, APILITE031, as a warning.
        var reports = PeerTestDoubles.Analyze(outcome.Output, new PeerAddedMemberAnalyzer());
        var report = Assert.Single(reports);
        Assert.Equal("APILITE031", report.Id);
        Assert.Equal(DiagnosticSeverity.Warning, report.Severity);

        // Expected: its location is the author's Payload declaration.
        Assert.Equal(SourcePath, report.Location.SourceTree?.FilePath);
        Assert.Equal("Payload", report.Location.SourceTree!.GetText()
            .ToString(report.Location.SourceSpan));

        // Expected: the message identifies the generic type and peer-added property.
        Assert.StartsWith(
            "Probe.Payload<T> has public property PeerAdded that",
            report.GetMessage(),
            StringComparison.Ordinal);
    }
}
