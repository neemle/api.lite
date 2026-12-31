using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.ApiLite.Tests;

// QA APIL-268, throwaway: the member facts beside what a REST endpoint built from the same source accepts and writes.
// The probes print what they see and assert nothing about it.
public sealed class QaApil268ProbeTests(ITestOutputHelper output)
{
    private const string Head = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Text.Json;
        using System.Text.Json.Serialization;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        """;

    private sealed record Built(WireShape Shape, Assembly? Assembly);

    private static Built Build(string types, string bodyType, MetadataReference[]? extra = null)
    {
        var source = Head + "namespace Qa {\n" + types
            + "\n[ApiController(\"qa\")] public sealed class Echoes { [Post(\"echo\")] public Task<Outcome<" + bodyType
            + ">> Echo(" + bodyType + " body) => Task.FromResult(Outcome<" + bodyType + ">.Ok(body)); }\n}";
        var compilation = GeneratorCompileHarness.Compile(
            "Qa" + Guid.NewGuid().ToString("N"), source,
            [.. GeneratedFixture.HostReferences(), .. extra ?? []], uniqueName: false);
        var controller = compilation.GetTypeByMetadataName("Qa.Echoes")!;
        var (method, operation) = OperationReader.Read(controller, ModelDeclarations.Read(compilation)).Single();
        var options = BuildProperties.None.GlobalOptions;
        var shape = WireShape.Of(
            method, operation, compilation, OpenApiWireSettings.From(options), ApiLiteBindings.From(options));
        var run = GeneratorCompileHarness.Run(compilation, new ApiGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        return new Built(shape, GeneratedFixture.Load(run));
    }

    private static async Task<(int Status, string Text)> Send(Assembly assembly, string body)
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(assembly, "/api/v1/qa/echo", sp, 1);
        var answer = await EndpointRuntimeHarness.InvokeAsync(
            endpoint, sp, new Dictionary<string, string>(), ctx =>
            {
                ctx.Request.Method = "POST";
                ctx.Request.ContentType = "application/json";
                ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
            });
        return (answer.StatusCode, answer.Text);
    }

    private const string Declared = """
        {
            public int? MaybeNone { get; set; }
            public int? MaybeFive { get; set; } = 5;
            public int? MaybeDefault { get; set; } = default;
            public string? Note { get; set; }
            public string? Noted { get; set; } = "x";
            public string Text { get; set; } = "t";
            public int Number { get; set; } = 3;
            public int Bare { get; set; }
            public int? InitFive { get; init; } = 5;
            public int? Assigned { get; set; }
            public DateTime Stamp { get; set; } = default;
            public Optional<int> Preset { get; set; } = Optional<int>.Of(3);
        }
        """;

    private const string Positionals =
        "(int A, int B = 7, int? C = null, int? D = 4, string? E = null, string F = \"x\");";

    private async Task Omitted(string label, Built built)
    {
        var members = built.Shape.Requests.First().Members;
        var required = members.Where(m => m.Required).Select(m => m.Name).ToArray();
        var sent = "{" + string.Join(",", required.Select(name => "\"" + name + "\":1")) + "}";
        var (status, text) = await Send(built.Assembly!, sent);
        output.WriteLine($"{label}: required=[{string.Join(",", required)}] sent {sent} -> {status} {text}");
        if (status != 200) return;
        using var echo = JsonDocument.Parse(text);
        foreach (var member in members.Where(m => !m.Required))
        {
            var present = echo.RootElement.TryGetProperty(member.Name, out var value);
            var holds = present && value.ValueKind != JsonValueKind.Null;
            output.WriteLine($"{label}.{member.Name}: fact Defaulted={member.Defaulted} Nullable={member.Value.Nullable}"
                + $" | REST after omission: {(present ? value.GetRawText() : "(absent)")}"
                + (holds == member.Defaulted ? "" : "   <== DIFFERS"));
        }
    }

    [Fact]
    public async Task Probe_omitted_members_of_the_hosts_own_types()
    {
        await Omitted("own", Build(
            "public sealed class Thing " + Declared.Replace("public DateTime Stamp", "public Thing() { Assigned = 9; }\n    public DateTime Stamp"),
            "Thing"));
        await Omitted("own-record", Build("public sealed record Pos" + Positionals, "Pos"));
    }

    private static byte[] Library(out MetadataReference reference)
    {
        var source = Head + """
            namespace Neemle.ApiLite
            {
                [AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
                public sealed class GrpcFieldAttribute(int number) : Attribute { public int Number => number; }
            }
            namespace Contracts
            {
                public sealed class Remote
            """ + Declared + "\n    public sealed record RemotePos" + Positionals
            + "\n    public sealed record Numbered([GrpcField(3)] string First, [property: GrpcField(4)] string Second);\n}";
        var library = GeneratorCompileHarness.Compile(
            "QaContracts" + Guid.NewGuid().ToString("N"), source, GeneratedFixture.HostReferences(),
            uniqueName: false);
        var bytes = GeneratorCompileHarness.Image(library);
        reference = MetadataReference.CreateFromImage(bytes);
        return bytes;
    }

    [Fact]
    public async Task Probe_omitted_members_of_a_referenced_assemblys_types()
    {
        var loaded = Assembly.Load(Library(out var reference));
        ResolveEventHandler resolve = (_, e) => new AssemblyName(e.Name).Name == loaded.GetName().Name ? loaded : null;
        AppDomain.CurrentDomain.AssemblyResolve += resolve;
        try
        {
            await Omitted("referenced", Build("", "Contracts.Remote", [reference]));
            await Omitted("referenced-record", Build("", "Contracts.RemotePos", [reference]));
            var numbered = Build("", "Contracts.Numbered", [reference]);
            output.WriteLine("referenced pinned numbers: " + string.Join(
                " ", numbered.Shape.Requests.First().Members.Select(m => m.Name + "=" + m.Number)));
        }
        finally
        {
            AppDomain.CurrentDomain.AssemblyResolve -= resolve;
        }
    }

    [Fact]
    public async Task Probe_null_beside_the_nullability_fact()
    {
        var built = Build("""
            public enum Colour { Red, Green }
            public sealed record Line(string Label);
            public sealed record All(
                int Plain, int? Maybe, string Text, string? Note, Line One, Line? Two, List<int> Numbers,
                List<string?> Names, List<string> Strict, Dictionary<string, Line> ByKey,
                Dictionary<string, int?> Counts, Optional<int> OptInt, Optional<string> OptText,
                Optional<int?> OptMaybe, Clearable<int> Clear, StrictNumeric<int> Numeric, object Any,
                JsonElement Element, ConfiguredFieldMap Fields, string[] Tags, List<Optional<int>> Each,
                List<Clearable<int>> Cleared, List<List<string>> Grid, byte[] Raw, Guid Key, Colour Hue,
                List<object> Things, Dictionary<string, object?> Bag);
            """, "All");
        var good = new Dictionary<string, string>
        {
            ["plain"] = "1", ["maybe"] = "1", ["text"] = "\"a\"", ["note"] = "\"a\"", ["one"] = "{\"label\":\"l\"}",
            ["two"] = "{\"label\":\"l\"}", ["numbers"] = "[1]", ["names"] = "[\"a\"]", ["strict"] = "[\"a\"]",
            ["byKey"] = "{\"k\":{\"label\":\"l\"}}", ["counts"] = "{\"k\":1}", ["optInt"] = "1", ["optText"] = "\"a\"",
            ["optMaybe"] = "1", ["clear"] = "1", ["numeric"] = "1", ["any"] = "1", ["element"] = "1",
            ["fields"] = "{\"k\":1}", ["tags"] = "[\"a\"]", ["each"] = "[1]", ["cleared"] = "[1]",
            ["grid"] = "[[\"a\"]]", ["raw"] = "\"AQ==\"", ["key"] = "\"0b4f8c55-2d1c-4c7a-9a35-6f2f9d2a7e11\"",
            ["hue"] = "1", ["things"] = "[1]", ["bag"] = "{\"k\":1}",
        };
        string Body(string name, string value) => "{" + string.Join(
            ",", good.Select(p => "\"" + p.Key + "\":" + (p.Key == name ? value : p.Value))) + "}";

        var (first, text) = await Send(built.Assembly!, Body("", ""));
        output.WriteLine($"all present -> {first} {text}");
        foreach (var member in built.Shape.Requests.Single(m => m.Name == "All").Members)
        {
            var (status, _) = await Send(built.Assembly!, Body(member.Name, "null"));
            output.WriteLine($"{member.Name} = null: fact Nullable={member.Value.Nullable} "
                + $"ThreeState={member.Value.ThreeState} | REST {status}"
                + ((status == 200) == member.Value.Nullable ? "" : "   <== DIFFERS"));
            if (member.Value.Element is not { } held) continue;
            var inside = good[member.Name].StartsWith('[') ? "[null]" : "{\"k\":null}";
            var (element, _) = await Send(built.Assembly!, Body(member.Name, inside));
            output.WriteLine($"{member.Name} = {inside}: fact element Nullable={held.Nullable} | REST {element}"
                + ((element == 200) == held.Nullable ? "" : "   <== DIFFERS"));
        }
    }

    [Fact]
    public async Task Probe_what_the_enum_facts_say_beside_what_rest_reads_and_writes()
    {
        var built = Build("""
            [JsonConverter(typeof(JsonStringEnumConverter<State>))]
            public enum State { Idle = 0, [JsonStringEnumMemberName("in-progress")] InProgress = 1 }
            public enum Plain { Low = 0, High = 1 }
            public sealed record Held(State State, Plain Plain);
            """, "Held");
        foreach (var e in built.Shape.Enums)
            output.WriteLine($"fact enum {e.Name}: underlying {e.Underlying}, "
                + string.Join(",", e.Members.Select(m => $"{m.Name}={m.Value}")));
        output.WriteLine("fact values: " + string.Join(" ", built.Shape.Requests.First().Members.Select(
            m => $"{m.Name}:{m.Value.Form}/{m.Value.Kind}")));
        foreach (var body in new[]
                 {
                     "{\"state\":\"in-progress\",\"plain\":1}", "{\"state\":\"InProgress\",\"plain\":1}",
                     "{\"state\":1,\"plain\":1}", "{\"state\":\"Idle\",\"plain\":\"High\"}",
                     "{\"state\":\"idle\",\"plain\":1}",
                 })
        {
            var (status, text) = await Send(built.Assembly!, body);
            output.WriteLine($"{body} -> {status} {text}");
        }
    }

    // The rules and required members of each action alone, beside the OpenAPI component of each of its types.
    [Theory]
    [InlineData("Records")]
    [InlineData("Wrapped")]
    [InlineData("Inherit")]
    [InlineData("Diamond")]
    [InlineData("Maps")]
    [InlineData("Generic")]
    public void Probe_rules_beside_the_document(string action)
    {
        const string types = """
            public sealed class Line { [Required, MaxLength(4)] public string? Code { get; set; } }
            public sealed record Positional(
                [property: MinLength(2), Email] string Mail, [property: Minimum(1)] int Rank = 1,
                [property: Required] string? Name = null);
            public sealed class Wraps
            {
                public Optional<string> Text { get; set; }
                [Minimum(1)] public Clearable<int> Clear { get; set; }
                [Maximum(5)] public int? Maybe { get; set; }
                [MaxItems(2)] public string[]? Tags { get; set; }
            }
            public class Base { [MaxLength(9)] public string? Shared { get; set; } [Valid] public Line? Part { get; set; } }
            public sealed class Derived : Base { [Pattern("^a$")] public string Own { get; set; } = "a"; }
            public sealed class Both { [Valid] public Line? Checked { get; set; } public Line? Unchecked { get; set; } }
            public sealed class Keyed { [Valid, MaxItems(3)] public Dictionary<string, Line>? ByKey { get; set; } }
            public sealed class Box<T> { [MaxLength(3)] public string? Tag { get; set; } public T? Value { get; set; } }
            public sealed class Boxed { [Valid] public Box<Line>? Box { get; set; } }
            """;
        var body = action switch
        {
            "Records" => "Positional", "Wrapped" => "Wraps", "Inherit" => "Derived", "Diamond" => "Both",
            "Maps" => "Keyed", _ => "Boxed",
        };
        var source = Head + "using Microsoft.AspNetCore.Http;\nnamespace Qa {\n" + types
            + "\n[ApiController(\"qa\")] public sealed class Ruled { [Post(\"r\")] public Task<IResult> Take(" + body
            + " body) => null!; }\n}";
        var compilation = GeneratorCompileHarness.Compile(
            "Qr" + Guid.NewGuid().ToString("N"), source, GeneratorCompileHarness.PlatformReferences(),
            uniqueName: false);
        foreach (var publish in new[] { "true", "false" })
        {
            var properties = new BuildProperties(
                new Dictionary<string, string> { ["build_property.ApiLitePublishValidation"] = publish });
            var run = GeneratorCompileHarness.Run(compilation, properties, new OpenApiGenerator());
            var constant = (string)GeneratorCompileHarness.EmitAndLoad(run).GetTypes()
                .Single(type => type.Name.EndsWith("OpenApi", StringComparison.Ordinal))
                .GetField("Schemas")!.GetRawConstantValue()!;
            using var schemas = JsonDocument.Parse("{" + constant + "}");
            var controller = compilation.GetTypeByMetadataName("Qa.Ruled")!;
            var (method, operation) = OperationReader.Read(controller, ModelDeclarations.Read(compilation)).Single();
            var options = properties.GlobalOptions;
            var shape = WireShape.Of(
                method, operation, compilation, OpenApiWireSettings.From(options), ApiLiteBindings.From(options));
            foreach (var message in shape.Requests)
            {
                if (!schemas.RootElement.TryGetProperty(message.Name, out var schema))
                {
                    output.WriteLine($"{action}/{publish} {message.Name}: no component of that name   <== DIFFERS");
                    continue;
                }

                var published = Published(schema).ToArray();
                var told = message.Members
                    .SelectMany(m => m.Rules.Select(r => m.Name + "." + r.Keyword + "=" + r.Value))
                    .Order(StringComparer.Ordinal).ToArray();
                var demanded = schema.TryGetProperty("required", out var names)
                    ? names.EnumerateArray().Select(n => n.GetString()!).ToArray()
                    : [];
                var marked = message.Members.Where(m => m.Required).Select(m => m.Name).ToArray();
                var same = published.SequenceEqual(told) && demanded.SequenceEqual(marked);
                output.WriteLine($"{action}/{publish} {message.Name}: rules [{string.Join("; ", told)}] required "
                    + $"[{string.Join(",", marked)}]" + (same
                        ? ""
                        : $"   <== DIFFERS, document rules [{string.Join("; ", published)}] required "
                          + $"[{string.Join(",", demanded)}]"));
            }
        }
    }

    private static IEnumerable<string> Published(JsonElement schema)
    {
        string[] shaping = ["type", "items", "$ref", "additionalProperties", "description"];
        var keywords = new List<string>();
        foreach (var property in schema.GetProperty("properties").EnumerateObject())
        foreach (var member in property.Value.EnumerateObject().Where(member => !shaping.Contains(member.Name)))
        {
            var stated = member.Name == "allOf"
                ? member.Value.EnumerateArray().SelectMany(further => further.EnumerateObject())
                : [member];
            keywords.AddRange(stated.Select(k => property.Name + "." + k.Name + "=" + k.Value.GetRawText()));
        }

        return keywords.Order(StringComparer.Ordinal);
    }
}
