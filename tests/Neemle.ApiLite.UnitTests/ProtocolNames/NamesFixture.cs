using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;

namespace Neemle.ApiLite.Tests;

internal static class NamesFixture
{
    internal const string Markers = """
        #nullable enable
        namespace Neemle.ApiLite
        {
            [System.AttributeUsage(System.AttributeTargets.Method)]
            public sealed class GrpcAttribute(string? method = null) : System.Attribute;

            [System.AttributeUsage(System.AttributeTargets.Method)]
            public sealed class SoapAttribute(string? operation = null) : System.Attribute;

            [System.AttributeUsage(System.AttributeTargets.Class)]
            public sealed class GrpcServiceAttribute(string? package = null, string? name = null) : System.Attribute;

            [System.AttributeUsage(System.AttributeTargets.Class)]
            public sealed class SoapServiceAttribute(string? @namespace = null, string? name = null) : System.Attribute;
        }
        """;

    private const string Head = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Text.Json.Serialization;
        using System.Threading;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        """;

    internal static string Shop(string declarations) => Head + "namespace Shop\n{\n" + declarations + "\n}\n";

    internal static string Controller(string name, string members, string attributes = "") =>
        "[ApiController(\"" + name + "\")]\n" + attributes + "\npublic sealed class " + name + "\n{\n" + members
        + "\n}\n";

    internal static CSharpCompilation Compile(string declarations, string assembly = "Shop.Orders") =>
        GeneratorCompileHarness.Compile(
            assembly,
            [GeneratorCompileHarness.Parse(Markers, path: "Markers.cs"),
                GeneratorCompileHarness.Parse(Shop(declarations), path: "Shop.cs")],
            GeneratorCompileHarness.WebReferences());

    internal static GeneratorDriver Driver(CSharpCompilation compilation, BuildProperties? properties = null) =>
        PipelineFixture.Driver(new ProtocolGenerator(), properties ?? BuildProperties.None)
            .RunGenerators(compilation);

    internal static IReadOnlyList<ProtocolOperation> Operations(CSharpCompilation compilation) =>
    [
        .. PipelineFixture.Read(Driver(compilation), ProtocolGenerator.NamesStep)
            .Select(output => output.Value)
            .OfType<ProtocolOperation>()
            .OrderBy(one => one.Action.Signature + one.Protocol, StringComparer.Ordinal),
    ];

    internal static ProtocolOperation Operation(CSharpCompilation compilation, string protocol) =>
        Operations(compilation).Single(one => one.Protocol == protocol);

    internal static string[] Names(CSharpCompilation compilation, string protocol) =>
    [
        .. ProtocolScopeNames.Of([.. Operations(compilation).Where(one => one.Protocol == protocol)])
            .Where(entry => entry.Shared)
            .Select(entry => entry.Name + ": " + entry.Owner)
            .Distinct()
            .Order(StringComparer.Ordinal),
    ];

    internal static string[] Errors(CSharpCompilation compilation) =>
    [
        .. Driver(compilation).GetRunResult().Diagnostics
            .Select(d => d.Id + " " + d.GetMessage())
            .Order(StringComparer.Ordinal),
    ];

    internal static string[] Errors(string declarations, string assembly = "Shop.Orders") =>
        Errors(Compile(declarations, assembly));

    internal static string Refused(string what, string protocol, string reason) =>
        "APILITE069 " + what + " cannot be carried by " + protocol + ": " + reason;
}
