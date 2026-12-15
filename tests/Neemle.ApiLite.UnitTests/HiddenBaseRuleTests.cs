using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class HiddenBaseRuleTests
{
    private const string LibraryName = "HiddenLibrary";

    private const string Hidden = "not checked: it is hidden by a member of the same name. ";

    private const string Advice = "Rename the member that hides it, or check the value in the action.";

    private const string Arrived = "toolong";

    private const string Request = """{"code":"toolong","c":"toolong","other":"toolong"}""";

    private const string Ignore = "System.Text.Json.Serialization.JsonIgnore";

    private const string Condition = "System.Text.Json.Serialization.JsonIgnoreCondition";

    private const string Named = "System.Text.Json.Serialization.JsonPropertyName";

    private const string Include = "System.Text.Json.Serialization.JsonInclude";

    private const string Usings = """
        using System;
        using System.Threading.Tasks;
        using System.Text.Json;
        using System.Text.Json.Serialization;
        using System.Text.Json.Serialization.Metadata;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Wire;

        """;

    private const string Ruled = "[Required, MaxLength(3)]";

    private const string Plain = $"public class Base {{ {Ruled} public string? Code {{ get; set; }} }}\n";

    private const string CamelCase = "JsonNamingPolicy.CamelCase";

    private const string SnakeCase = "JsonNamingPolicy.SnakeCaseLower";

    private const string NoPolicy = "null";

    private const string Tool = """
        public sealed class Thing { public string Seen { get; set; } = ""; }
        public static class ThingView { public static string Render(Thing thing) => thing.Seen; }
        [JsonSerializable(typeof(Thing))] public sealed class ThingJson { }

        public sealed class Tools
        {
            [McpTool("probe.create", Description = "d", Mask = "Thing not found or access denied",
                View = typeof(ThingView), Serialized = typeof(ThingJson))]
            public Task<Outcome<Thing>> Create(Payload body) =>
                Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = body.Name }));
        }

        [McpToolHost]
        public partial class ToolHost
        {
            public Task Audit(
                object pat, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                Task.CompletedTask;
        }
        """;

    private static readonly Dictionary<string, Shape> Shapes = new()
    {
        ["none"] = Heir(""),
        ["internal-property"] = Heir("internal new string? Code { get; set; }"),
        ["internal-field"] = Heir("internal new int Code = 0;"),
        ["field"] = Heir("public new int Code = 0;"),
        ["method"] = Heir("public new void Code() { }"),
        ["static-field"] = Heir("public new static int Code = 0;"),
        ["static-property"] = Heir("public new static int Code { get; set; }"),
        ["nested-type"] = Heir("public new class Code { }"),
        ["event"] = Heir("public new event Action? Code;"),
        ["ignored"] = Property($"[{Ignore}]"),
        ["ignored-always"] = Property($"[{Ignore}(Condition = {Condition}.Always)]"),
        ["renamed"] = Property($"[{Named}(\"other\")]"),
        ["renamed-case"] = Property($"[{Named}(\"Code\")]"),
        ["included-internal"] = Heir($"[{Include}] internal new string? Code {{ get; set; }}"),
        ["included-field"] = Heir($"[{Include}] public new string? Code = null;"),
        ["lite-renamed"] = Property("[Neemle.JsonLite.JsonLiteName(\"other\")]"),
        ["lite-ignored"] = Property("[Neemle.JsonLite.JsonLiteIgnore]"),
        ["wire-ignored"] = Property("[WireIgnore]"),
        ["configured-ignored"] = (Plain, "public sealed class DropAttribute : Attribute { }\n"
            + Host("[Drop] public new string? Code { get; set; }")),
        ["redeclared"] = Property(""),
        ["ignored-never"] = Property($"[{Ignore}(Condition = {Condition}.Never)]"),
        ["ignored-null"] = Property($"[{Ignore}(Condition = {Condition}.WhenWritingNull)]"),
        ["ignored-default"] = Property($"[{Ignore}(Condition = {Condition}.WhenWritingDefault)]"),
        ["ignored-writing"] = Property($"[{Ignore}(Condition = {Condition}.WhenWriting)]"),
        ["ignored-reading"] = Property($"[{Ignore}(Condition = {Condition}.WhenReading)]"),
        ["wire-ignored-null"] = Property("[WireIgnore(Condition = WireIgnoreCondition.WhenWritingNull)]"),
        ["renamed-same"] = Property($"[{Named}(\"code\")]"),
        ["get-only"] = Heir("public new string? Code => \"ok\";"),
        ["init"] = Heir("public new string? Code { get; init; }"),
        ["private-new"] = Heir("private new int Code { get; set; }"),
        ["base-named"] = (BaseNamed("c"), Host("public new string? Code { get; set; }")),
        ["base-named-same"] = (BaseNamed("c"), Host($"[{Named}(\"c\")] public new string? Code {{ get; set; }}")),
        ["middle-ignored"] = (Plain, Redeclaring($"[{Ignore}]") + Host("", "Middle")),
        ["middle-ignored-redeclared"] = (Plain,
            Redeclaring($"[{Ignore}]") + Host("public new string? Code { get; set; }", "Middle")),
        ["middle-hidden"] = (Plain, Redeclaring(Ruled) + Host("internal new int Code = 0;", "Middle")),
        ["middle-unruled-hidden"] = (Plain, Redeclaring("") + Host("internal new int Code = 0;", "Middle")),
        ["override-hidden"] = (
            $"public class Base {{ {Ruled} public virtual string? Code {{ get; set; }} }}\n",
            "public class Middle : Base { public override string? Code { get; set; } }\n"
                + Host("internal new int Code = 0;", "Middle")),
        ["base-private-set"] = (Settable("get; private set;"), Host("internal new int Code = 0;")),
        ["base-internal-set"] = (Settable("get; internal set;"), Host("internal new int Code = 0;")),
        ["base-get-only"] = (Settable("get;"), Host("internal new int Code = 0;")),
        ["base-included-set"] = (
            $"public class Base {{ {Ruled} [{Include}] public string? Code {{ get; internal set; }} }}\n",
            Host("internal new int Code = 0;")),
    };

    private static readonly Dictionary<string, Shape> Namings = new()
    {
        ["no-policy"] = new(Plain, Host(Redeclare("Code", $"[{Named}(\"code\")]")))
        { Policy = NoPolicy, Sent = """{"Code":"toolong"}""" },
        ["snake-named-heir"] = new(Unnamed("UserName"), Host(Redeclare("UserName", $"[{Named}(\"userName\")]")))
        { Policy = SnakeCase, Member = "UserName", Sent = """{"user_name":"toolong"}""" },
        ["snake-named-base"] = new(BaseNamed("userName", "UserName"), Host(Redeclare("UserName")))
        { Policy = SnakeCase, Member = "UserName", Sent = """{"userName":"toolong"}""" },
        ["camel-acronym"] = new(Unnamed("IPAddress"), Host(Redeclare("IPAddress", $"[{Named}(\"iPAddress\")]")))
        { Member = "IPAddress", Sent = """{"ipAddress":"toolong"}""" },
    };

    [Theory(DisplayName = "[SEC] a base rule hidden by a member that does not take its place in the request "
        + "is reported")]
    [InlineData("internal-property", true, true, true)]
    [InlineData("internal-field", true, true, true)]
    [InlineData("field", true, true, true)]
    [InlineData("method", true, true, true)]
    [InlineData("static-field", true, true, true)]
    [InlineData("static-property", true, true, true)]
    [InlineData("nested-type", true, true, true)]
    [InlineData("event", true, true, true)]
    [InlineData("ignored", true, true, true)]
    [InlineData("ignored-always", true, true, true)]
    [InlineData("renamed", true, true, true)]
    [InlineData("renamed-case", true, true, true)]
    [InlineData("included-internal", true, true, false)]
    [InlineData("included-field", true, true, false)]
    [InlineData("lite-renamed", true, false, false)]
    [InlineData("lite-ignored", true, false, false)]
    [InlineData("wire-ignored", true, false, false)]
    [InlineData("configured-ignored", true, false, false)]
    [InlineData("base-named", true, true, true)]
    [InlineData("middle-ignored", true, true, true)]
    [InlineData("middle-hidden", true, true, false)]
    [InlineData("override-hidden", true, true, true)]
    [InlineData("base-included-set", true, true, true)]
    [InlineData("renamed-same", false, true, false)]
    public Task A_hidden_base_rule_is_reported(string shape, bool jsonlite, bool stj, bool arrives) =>
        Prove(shape, jsonlite, stj, arrives);

    [Theory(DisplayName = "a member that takes the base property's place, or a base property nothing fills, "
        + "draws nothing")]
    [InlineData("redeclared")]
    [InlineData("ignored-never")]
    [InlineData("ignored-null")]
    [InlineData("ignored-default")]
    [InlineData("ignored-writing")]
    [InlineData("ignored-reading")]
    [InlineData("wire-ignored-null")]
    [InlineData("get-only")]
    [InlineData("init")]
    [InlineData("base-named-same")]
    [InlineData("middle-ignored-redeclared")]
    [InlineData("middle-unruled-hidden")]
    [InlineData("base-private-set")]
    [InlineData("base-internal-set")]
    [InlineData("base-get-only")]
    public Task A_replaced_or_unfilled_base_property_draws_nothing(string shape) =>
        Prove(shape, false, false, false);

    [Theory(DisplayName = "[SEC] under stj a property with no name attribute does not compare equal to a name "
        + "attribute, so the hidden rule is reported beside the value that arrives")]
    [InlineData("no-policy", false)]
    [InlineData("snake-named-heir", false)]
    [InlineData("snake-named-base", false)]
    [InlineData("camel-acronym", false)]
    [InlineData("no-policy", true)]
    public async Task A_name_the_stj_context_writes_is_not_guessed(string naming, bool wholeBodyReferenced)
    {
        var shape = Namings[naming];
        if (wholeBodyReferenced) shape = shape with { Base = shape.Base + shape.Heir, Heir = "" };
        foreach (var referenced in wholeBodyReferenced ? new[] { true } : [false, true])
            foreach (var mode in new[] { "jsonlite", "stj" })
            {
                var row = await Send(shape, referenced, mode);
                var stj = mode == "stj";
                var report = wholeBodyReferenced ? "APILITE030" : "APILITE032";
                var where = $"{naming} referenced={referenced} {mode}: {row.Status} {row.Text} "
                    + string.Join(" | ", row.Reports.Select(d => d.ToString()));

                Assert.True(string.Join(",", row.Reports.Select(d => d.Id)) == (stj ? report : ""), where);
                Assert.True(row.Status == 200, where);
                Assert.True(Result(row.Text) == (stj ? Arrived : "<null>"), where);
            }
    }

    [Theory(DisplayName = "a hider with the base property's own name attribute, or neither with one, draws nothing "
        + "under any naming policy")]
    [InlineData("redeclared")]
    [InlineData("base-named-same")]
    public async Task The_same_stated_names_draw_nothing(string shape)
    {
        foreach (var policy in new[] { CamelCase, NoPolicy, SnakeCase })
            foreach (var referenced in new[] { false, true })
                foreach (var mode in new[] { "jsonlite", "stj" })
                {
                    var row = await Send(Shapes[shape] with { Policy = policy }, referenced, mode);

                    Assert.Empty(row.Reports);
                    Assert.Equal(200, row.Status);
                    Assert.Equal("<null>", Result(row.Text));
                }
    }

    [Theory(DisplayName = "[SEC] a referenced tool body with a hidden rule is reported as the codec in use names it")]
    [InlineData("jsonlite", "")]
    [InlineData("stj", "APILITE030")]
    public void A_referenced_tool_body_follows_the_codec(string mode, string ids)
    {
        const string library = $"public record Base {{ {Ruled} public string? Code {{ get; init; }} }}\n"
            + "public sealed record Payload(string Name) : Base\n"
            + "{ [JsonPropertyName(\"code\")] public new string? Code { get; init; } }\n";
        var image = MetadataReference.CreateFromImage(Library(library, false));
        var compilation = GeneratorCompileHarness.Compile(
            "HiddenTool", Usings + Tool, [.. GeneratorCompileHarness.ShippedReferences(), image]);
        var properties = new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.ApiLiteJson"] = mode,
        });

        var run = GeneratorCompileHarness.Run(
            compilation, properties, new McpToolGenerator(), new ValidationGenerator());

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal(ids, string.Join(",", run.Diagnostics
            .Where(d => d.Id.StartsWith("APILITE", StringComparison.Ordinal)).Select(d => d.Id)));
    }

    [Theory(DisplayName = "[SEC] a base rule the validator still reads is checked under both codecs")]
    [InlineData("none")]
    [InlineData("private-new")]
    public async Task A_rule_the_validator_reads_is_checked(string shape)
    {
        foreach (var mode in new[] { "jsonlite", "stj" })
        {
            var row = await Send(Shapes[shape], false, mode);

            Assert.Empty(row.Reports);
            Assert.Equal(400, row.Status);
            Assert.Contains("Code", row.Text, StringComparison.Ordinal);
        }
    }

    [Theory(DisplayName = "[SEC] an internal member of a friend library hides the rule and is reported; without "
        + "InternalsVisibleTo the rule is checked")]
    [InlineData("internal new string? Code { get; set; }", true)]
    [InlineData("internal new int Code = 0;", true)]
    [InlineData("internal new string? Code { get; set; }", false)]
    [InlineData("internal new int Code = 0;", false)]
    public async Task A_friend_librarys_internal_member_hides(string member, bool friend)
    {
        foreach (var mode in new[] { "jsonlite", "stj" })
        {
            var row = await Send((Plain + Middle(member), Host("", "Middle")), true, mode, friend);

            Assert.Equal(friend ? ["APILITE032"] : [], row.Reports.Select(d => d.Id));
            Assert.Equal(friend ? 200 : 400, row.Status);
            if (friend) Assert.Equal(mode == "stj" ? Arrived : "<null>", Result(row.Text));
        }
    }

    [Fact(DisplayName = "[SEC] a base property filled through a constructor is reported beside the value that "
        + "arrives under stj")]
    public async Task A_constructor_bound_property_is_reported()
    {
        const string library = $"public class Base {{ public Base(string? code) {{ Code = code; }} "
            + $"{Ruled} public string? Code {{ get; }} }}\n";
        var heir = Host("public Host(string? code) : base(code) { } public new int Code = 0;");
        foreach (var referenced in new[] { false, true })
        {
            var row = await Send((library, heir), referenced, "stj");

            Assert.Equal(["APILITE032"], row.Reports.Select(d => d.Id));
            Assert.Equal(200, row.Status);
            Assert.Equal(Arrived, Result(row.Text));
        }
    }

    [Fact(DisplayName = "a base property only a constructor the serializer cannot call names draws nothing")]
    public void A_private_constructor_fills_nothing()
    {
        const string library = $"public class Base {{ public Base(string? code) {{ Code = code; }} "
            + $"{Ruled} public string? Code {{ get; }} }}\n";
        var heir = Host("public Host() : base(null) { } public Host(int size) : base(null) { } "
            + "private Host(string code) : base(code) { } public new int Code = 0;");
        foreach (var referenced in new[] { false, true })
            Assert.Empty(Generate((library, heir), referenced, "stj", true).Reports);
    }

    [Theory(DisplayName = "a hidden rule already reported as an error gets no second report")]
    [InlineData("[Pattern(\"(?=a)\")]", "APILITE043")]
    [InlineData("[Required(ErrorMessage = \"{Nope}\")]", "APILITE041")]
    [InlineData("[Minimum(1)]", "APILITE042")]
    [InlineData("[Required] [Pattern(\"(?=a)\")]", "APILITE032,APILITE043")]
    public void A_diagnosed_rule_is_not_reported_twice(string rules, string atSource)
    {
        var library = $"public class Base {{ {rules} public string? Code {{ get; set; }} }}\n";
        var heir = Host("internal new int Code = 0;");

        var source = Generate((library, heir), false, "jsonlite", true).Reports;
        var referenced = Generate((library, heir), true, "jsonlite", true).Reports;

        Assert.Equal(atSource.Split(','), source.Select(d => d.Id).Order(StringComparer.Ordinal));
        Assert.Equal(["APILITE032"], referenced.Select(d => d.Id));
    }

    [Theory(DisplayName = "[SEC] a referenced body whose only rule is hidden is reported as not validated")]
    [InlineData("public new int Code = 0;", "APILITE030")]
    [InlineData("public new string? Code { get; set; }", "")]
    public void A_referenced_body_with_a_hidden_rule_has_rules(string member, string ids)
    {
        var run = Generate((Plain + Host(member), ""), true, "jsonlite", false);

        Assert.Equal(ids, string.Join(",", run.Reports.Select(d => d.Id)));
    }

    private static async Task Prove(string shape, bool jsonlite, bool stj, bool arrives)
    {
        foreach (var referenced in new[] { false, true })
            foreach (var mode in new[] { "jsonlite", "stj" })
            {
                var row = await Send(Shapes[shape], referenced, mode);
                var reported = mode == "stj" ? stj : jsonlite;
                var where = $"{shape} referenced={referenced} {mode}";
                var atHost = row.Reports.Where(d => At(d, "Host")).ToList();
                var atMiddle = shape.StartsWith("middle-ignored", StringComparison.Ordinal) ? 1 : 0;

                Assert.True(atHost.Count == (reported ? 1 : 0)
                        && row.Reports.Count(d => At(d, "Middle")) == atMiddle
                        && row.Reports.Count == atHost.Count + atMiddle,
                    $"{where}: {string.Join(" | ", row.Reports.Select(d => d.ToString()))}");
                Assert.All(atHost, report => Told(report, shape is "middle-hidden" or "override-hidden"
                    ? "Middle.Code"
                    : "Base.Code"));
                Assert.All(row.Reports.Except(atHost), report => Told(report, "Base.Code"));
                Assert.True(row.Status == 200, $"{where}: {row.Status} {row.Text}");
                Assert.True((mode == "stj" && arrives ? Arrived : "<null>") == Result(row.Text), where + row.Text);
            }
    }

    private static bool At(Diagnostic report, string type) =>
        report.GetMessage().Contains($"of 'Wire.{type}' carries", StringComparison.Ordinal);

    private static void Told(Diagnostic report, string member)
    {
        Assert.Equal("APILITE032", report.Id);
        Assert.Contains($"property '{member}' of", report.GetMessage(), StringComparison.Ordinal);
        Assert.Contains(Hidden, report.GetMessage(), StringComparison.Ordinal);
        Assert.EndsWith(Advice, report.GetMessage(), StringComparison.Ordinal);
    }

    private static (string, string) Heir(string member) => (Plain, Host(member));

    private static (string, string) Property(string attribute) =>
        Heir($"{attribute} public new string? Code {{ get; set; }}");

    private static string Host(string member, string from = "Base") =>
        $"public class Host : {from} {{ {member} }}\n";

    private static string Middle(string member) => $"public class Middle : Base {{ {member} }}\n";

    private static string Redeclaring(string attribute) =>
        Middle($"{attribute} public new string? Code {{ get; set; }}");

    private static string BaseNamed(string name, string member = "Code") =>
        $"public class Base {{ {Ruled} [{Named}(\"{name}\")] public string? {member} {{ get; set; }} }}\n";

    private static string Unnamed(string member) =>
        $"public class Base {{ {Ruled} public string? {member} {{ get; set; }} }}\n";

    private static string Redeclare(string member, string attribute = "") =>
        $"{attribute} public new string? {member} {{ get; set; }}";

    private static string Settable(string accessors) =>
        $"public class Base {{ {Ruled} public string? Code {{ {accessors} }} }}\n";

    private static string Result(string text)
    {
        using var document = JsonDocument.Parse(text);
        return document.RootElement.EnumerateObject()
            .Where(p => p.Name.Equals("result", StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Value.GetString())
            .FirstOrDefault() ?? text;
    }

    private static string Endpoint(Shape shape, bool stj) => $$"""
        public sealed record Seen(string Result);

        [ApiController("p")]
        public sealed class Controller
        {
            [Post("one")]
            public Task<Outcome<Seen>> Create(Host body) =>
                Task.FromResult(Outcome<Seen>.Ok(new Seen(((Base)body).{{shape.Member}} ?? "<null>")));
        }

        """ + (stj ? $$"""
        [JsonSerializable(typeof(Host))]
        [JsonSerializable(typeof(Seen))]
        public sealed class Context() : JsonSerializerContext(null)
        {
            private static readonly JsonSerializerOptions Wire = new()
            {
                PropertyNamingPolicy = {{shape.Policy}},
                TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
            };

            public static Context Default { get; } = new();

            protected override JsonSerializerOptions? GeneratedSerializerOptions => null;

            public override JsonTypeInfo? GetTypeInfo(Type type) => Wire.GetTypeInfo(type);

            public JsonTypeInfo<Host> Host => (JsonTypeInfo<Host>)Wire.GetTypeInfo(typeof(Host));

            public JsonTypeInfo<Seen> Seen => (JsonTypeInfo<Seen>)Wire.GetTypeInfo(typeof(Seen));
        }
        """ : "");

    private static (List<Diagnostic> Reports, Compilation Output, byte[]? Library) Generate(
        Shape shape, bool referenced, string mode, bool friend)
    {
        var (library, heir) = (shape.Base, shape.Heir);
        var references = GeneratorCompileHarness.PlatformReferences().ToList();
        var image = referenced ? Library(library, friend) : null;
        if (image is not null) references.Add(MetadataReference.CreateFromImage(image));
        var source = Usings + (referenced ? "" : library) + heir + Endpoint(shape, mode == "stj");
        var properties = new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.ApiLiteJson"] = mode,
            ["build_property.JsonLiteIgnoreAttributes"] = "Wire.DropAttribute",
        });
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("HiddenHost", source, references, uniqueName: false), properties,
            new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        Assert.All(run.Result.Results, result => Assert.Null(result.Exception));
        var reports = run.Diagnostics.Where(d => d.Id.StartsWith("APILITE", StringComparison.Ordinal)).ToList();
        return (reports, run.Output, image);
    }

    private static byte[] Library(string library, bool friend)
    {
        var visible = friend
            ? "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"HiddenHost\")]\n"
            : "";
        var compilation = GeneratorCompileHarness.Compile(
            LibraryName, Usings.Replace("namespace Wire;", visible + "namespace Wire;") + library,
            GeneratorCompileHarness.PlatformReferences(), uniqueName: false);
        return Image(compilation);
    }

    private static byte[] Image(Compilation compilation)
    {
        using var stream = new MemoryStream();
        var emitted = compilation.Emit(stream);
        Assert.True(emitted.Success, string.Join(Environment.NewLine,
            emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        return stream.ToArray();
    }

    private static async Task<(List<Diagnostic> Reports, int Status, string Text)> Send(
        Shape shape, bool referenced, string mode, bool friend = true)
    {
        var (reports, output, image) = Generate(shape, referenced, mode, friend);
        var assembly = Load(image, Image(output));
        var services = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(assembly, "/api/v1/p/one", services, 1);
        var answer = await EndpointRuntimeHarness.InvokeAsync(
            endpoint, services, new Dictionary<string, string>(), context =>
            {
                context.Request.Method = "POST";
                context.Request.ContentType = "application/json";
                context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(shape.Sent));
            });
        return (reports, answer.StatusCode, answer.Text);
    }

    private static Assembly Load(byte[]? library, byte[] host)
    {
        var context = new AssemblyLoadContext("HiddenHost", isCollectible: false);
        if (library is not null)
        {
            var loaded = context.LoadFromStream(new MemoryStream(library));
            context.Resolving += (_, name) => name.Name == LibraryName ? loaded : null;
        }

        var assembly = context.LoadFromStream(new MemoryStream(host));
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    private sealed record Shape(string Base, string Heir)
    {
        public string Policy { get; init; } = CamelCase;

        public string Member { get; init; } = "Code";

        public string Sent { get; init; } = Request;

        public static implicit operator Shape((string Base, string Heir) source) => new(source.Base, source.Heir);
    }
}
