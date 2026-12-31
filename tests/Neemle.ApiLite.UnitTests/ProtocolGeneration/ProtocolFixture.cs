using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;

namespace Neemle.ApiLite.Tests;

// APIL-236: the sources the protocol generator tests share. The package ships no marker attribute yet, so the two are
// declared here, under the metadata names the generator matches.
internal static class ProtocolFixture
{
    internal const string Markers = """
        namespace Neemle.ApiLite
        {
            [System.AttributeUsage(System.AttributeTargets.Method)]
            public sealed class GrpcAttribute : System.Attribute;

            [System.AttributeUsage(System.AttributeTargets.Method)]
            public sealed class SoapAttribute : System.Attribute;
        }
        """;

    internal const string NoVerb =
        "it carries no [Get], [Post], [Put] or [Delete], so it is no REST action; add the verb or remove the marker";

    internal const string NoController =
        "REST maps no action of its class, which needs [ApiController] and is no record; declare the action in such a "
        + "class or remove the marker";

    internal const string Stj =
        "ApiLiteJson is stj and a protocol needs the json.lite path; remove the ApiLiteJson property or the marker";

    // A method with no verb, marked for gRPC, in a controller.
    internal static readonly string Unverbed = Orders("[Grpc] public Task Reset() => Task.CompletedTask;");

    // One action of each verb, each marked for both protocols.
    internal static readonly string Marked = Orders("""
        [Grpc] [Soap] [Get("one")] public Task Read() => Task.CompletedTask;
        [Grpc] [Soap] [Post("")] public Task Add() => Task.CompletedTask;
        [Grpc] [Soap] [Put("one")] public Task Change() => Task.CompletedTask;
        [Grpc] [Soap] [Delete("one")] public Task Remove() => Task.CompletedTask;
        """);

    internal static string Source(string types) =>
        "using System.Threading.Tasks;\nusing Neemle.ApiLite;\nnamespace Shop\n{\n" + types + "\n}\n";

    internal static string Orders(string members) =>
        Source("[ApiController(\"orders\")]\npublic sealed class OrdersController\n{\n" + members + "\n}");

    internal static BuildProperties Json(string value) =>
        new(new Dictionary<string, string> { ["build_property.ApiLiteJson"] = value });

    // The marker declarations and the source, as one assembly.
    internal static CSharpCompilation Compile(string source, params MetadataReference[] more) =>
        GeneratorCompileHarness.Compile(
            "Protocols_" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(Markers, path: "Markers.cs"),
                GeneratorCompileHarness.Parse(source, path: "Shop.cs")],
            [.. GeneratorCompileHarness.ShippedReferences(), .. more]);

    internal static GeneratorCompileHarness.Outcome Run(
        CSharpCompilation compilation, BuildProperties? properties = null) =>
        GeneratorCompileHarness.Run(compilation, properties ?? BuildProperties.None, new ProtocolGenerator());

    internal static string[] Messages(GeneratorCompileHarness.Outcome outcome) =>
        [.. outcome.Diagnostics.Select(d => d.Id + " " + d.GetMessage()).Order(StringComparer.Ordinal)];
}
