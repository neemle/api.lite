using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60: a controller or an [McpToolHost] declared in the GLOBAL namespace. The generators used to write the global
// namespace as the display string "<global namespace>" and join it with the type name, which is not C#: Composer 0.6.0
// took the text unchecked, Composer 0.7.1 refuses what it cannot read back (EMIT001). The global namespace is the
// empty namespace: the type is written as global::C, and a host is declared outside any namespace block.
[Trait("Layer", "Unit")]
public sealed class GlobalNamespaceEmissionTests
{
    private const string Marker = "<global namespace>";

    private const string Usings = "using System; using System.Threading.Tasks; using Microsoft.AspNetCore.Http; "
        + "using Neemle.ApiLite;\n";

    private const string Controller = "[ApiController(\"things\")] public class C { [Get(\"\")] "
        + "public Task<IResult> List() => Task.FromResult(Results.Ok()); }";

    // A row's declaration, and how the generated endpoints name the controller's type.
    public static TheoryData<string, string> Declarations => new()
    {
        { Controller, "new global::C(" },
        { "namespace N { " + Controller + " }", "new global::N.C(" },
        { "namespace A.B { " + Controller + " }", "new global::A.B.C(" },
        { "namespace @event.Api { " + Controller + " }", "new global::@event.Api.C(" },
    };

    private static EndpointRuntimeHarness.Built Build(string declaration) =>
        EndpointRuntimeHarness.Build("GlobalNamespace", Usings + declaration);

    [Theory(DisplayName = "a controller in the global namespace (and one in a namespace) generates its endpoints "
                          + "with no diagnostic of any severity")]
    [MemberData(nameof(Declarations))]
    public void A_controller_generates_without_a_diagnostic(string declaration, string expected)
    {
        var built = Build(declaration);

        Assert.Empty(built.GeneratorDiagnostics);
        Assert.Contains(expected, built.Source, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the endpoints of a controller name its type as global::C or global::N.C and never as "
                          + "the display string of the global namespace")]
    [MemberData(nameof(Declarations))]
    public void A_controller_type_is_written_as_a_global_type(string declaration, string expected)
    {
        var source = Build(declaration).Source;

        Assert.Contains(expected, source, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, source, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the generated endpoints of a controller in the global namespace (and in a namespace) "
                          + "compile without an error")]
    [MemberData(nameof(Declarations))]
    public void The_generated_endpoints_compile(string declaration, string expected)
    {
        var built = Build(declaration);

        Assert.Contains(expected, built.Source, StringComparison.Ordinal);
        EndpointRuntimeHarness.AssertNoErrors("emit", built.EmitDiagnostics);
        Assert.NotNull(built.Bytes);
    }

    private const string HostUsings = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        """;

    // The types of the host fixture, with no using: the global host is HostUsings + HostTypes, a namespaced one wraps
    // HostTypes in a namespace block.
    private const string HostTypes = """
        public sealed record Thing(Guid Id, string Name);

        public static class ThingView
        {
            public static string Render(Thing thing) => thing.Name;
        }

        [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
        public sealed class ThingJson() : System.Text.Json.Serialization.JsonSerializerContext(null)
        {
            public static ThingJson Default { get; } = new();

            protected override System.Text.Json.JsonSerializerOptions? GeneratedSerializerOptions => null;

            public override System.Text.Json.Serialization.Metadata.JsonTypeInfo? GetTypeInfo(Type type) => null;

            public System.Text.Json.Serialization.Metadata.JsonTypeInfo<Thing> Thing =>
                (System.Text.Json.Serialization.Metadata.JsonTypeInfo<Thing>)
                    System.Text.Json.JsonSerializerOptions.Default.GetTypeInfo(typeof(Thing));
        }

        public class Tools
        {
            [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
            [McpTool("global.ping", Description = "ping", Mask = "Masked answer",
                View = typeof(ThingView), Serialized = typeof(ThingJson))]
            public Task<Outcome<Thing>> Ping() => Task.FromResult(Outcome<Thing>.Ok(new Thing(Guid.Empty, "ran")));
        }

        [McpToolHost]
        public partial class GlobalMcp : McpHost
        {
            protected override Task<string?> AdmitTenancy(
                IServiceProvider services, string rpcId, Guid userId, McpTenancyClass scope,
                string? tenantArg, string? scopeArg, string? kind, string? idValue) =>
                Task.FromResult<string?>(null);
        }
        """;

    private const string Host = HostUsings + HostTypes;

    private static string HostIn(string ns) => HostUsings + "namespace " + ns + "\n{\n" + HostTypes + "\n}\n";

    [Fact(DisplayName = "an [McpToolHost] in the global namespace generates its tools and its registration with no "
                        + "diagnostic of any severity")]
    public void A_global_host_generates_without_a_diagnostic()
    {
        var built = McpSecurityHarness.Compile(Host);

        Assert.Empty(built.Diagnostics);
        Assert.Contains("partial class GlobalMcp", built.Tools, StringComparison.Ordinal);
        Assert.Contains("partial class GlobalMcp", built.RegistrationText, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an [McpToolHost] in the global namespace is declared outside any namespace block and the "
                        + "text never holds the display string of the global namespace")]
    public void A_global_host_is_not_wrapped_in_a_namespace()
    {
        var built = McpSecurityHarness.Compile(Host);

        foreach (var text in new[] { built.Tools, built.RegistrationText })
        {
            Assert.Contains("partial class GlobalMcp", text, StringComparison.Ordinal);
            Assert.DoesNotContain(Marker, text, StringComparison.Ordinal);
            Assert.DoesNotMatch(new Regex(@"^\s*namespace\b", RegexOptions.Multiline), text);
        }
    }

    [Fact(DisplayName = "the generated sources of an [McpToolHost] in the global namespace compile and the host "
                        + "registers itself")]
    public void The_generated_host_compiles_and_registers()
    {
        var built = McpSecurityHarness.Compile(Host, loaded: true);

        Assert.DoesNotContain(built.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.NotNull(built.Registration);
    }

    // The namespaces a host is declared in besides the global one: a dotted one, whose display string is the whole
    // A.B, and one with a keyword segment, whose display string (@event.Api) is not the metadata name a compilation
    // resolves a type with (event.Api): the host is found by the metadata name.
    public static TheoryData<string> Namespaces => new() { "A.B", "@event.Api" };

    [Theory(DisplayName = "an [McpToolHost] in a dotted or keyword-segment namespace generates its tools and its "
                          + "registration inside that very namespace, with no diagnostic of any severity")]
    [MemberData(nameof(Namespaces))]
    public void A_namespaced_host_is_declared_in_its_namespace(string ns)
    {
        var built = McpSecurityHarness.Compile(HostIn(ns));
        var declaration = new Regex(@"^\s*namespace\s+" + Regex.Escape(ns) + @"\s*(;|\{|$)", RegexOptions.Multiline);

        Assert.Empty(built.Diagnostics);
        foreach (var text in new[] { built.Tools, built.RegistrationText })
        {
            Assert.Contains("partial class GlobalMcp", text, StringComparison.Ordinal);
            Assert.Matches(declaration, text);
        }
    }

    [Theory(DisplayName = "the registration of an [McpToolHost] in a dotted or keyword-segment namespace is generated "
                          + "on its own, in that namespace, and creates the host by its qualified name")]
    [MemberData(nameof(Namespaces))]
    public void A_namespaced_host_has_its_own_registration(string ns)
    {
        var text = McpSecurityHarness.Compile(HostIn(ns)).RegistrationText;
        var declaration = new Regex(@"^\s*namespace\s+" + Regex.Escape(ns) + @"\s*(;|\{|$)", RegexOptions.Multiline);

        Assert.Matches(declaration, text);
        Assert.Contains("new global::" + ns + ".GlobalMcp(", text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the generated sources of an [McpToolHost] in a dotted or keyword-segment namespace "
                          + "compile and the host registers itself")]
    [MemberData(nameof(Namespaces))]
    public void A_namespaced_host_compiles_and_registers(string ns)
    {
        var built = McpSecurityHarness.Compile(HostIn(ns), loaded: true);

        Assert.DoesNotContain(built.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.NotNull(built.Registration);
    }

    // A host the generators leave alone, as before the keyword-segment fix: the generated part would name a type that
    // is neither the nested nor the generic host (it declares a top-level non-generic partial class of the same name).
    public static TheoryData<string, string> HostsTheGeneratorsSkip => new()
    {
        { "generic", HostIn("N").Replace("class GlobalMcp : McpHost", "class GlobalMcp<T> : McpHost") },
        {
            "nested",
            HostIn("N").Replace("[McpToolHost]", "public partial class Holder\n{\n[McpToolHost]")[..^2] + "}\n}\n"
        },
    };

    [Theory(DisplayName = "an [McpToolHost] that is generic or nested in another type generates neither tools nor a "
                          + "registration, and no diagnostic")]
    [MemberData(nameof(HostsTheGeneratorsSkip))]
    public void A_generic_or_nested_host_generates_nothing(string shape, string source)
    {
        var built = McpSecurityHarness.Compile(source);

        Assert.Empty(built.Diagnostics);
        Assert.True(built.Tools.Length == 0, shape + " host: " + built.Tools);
        Assert.True(built.RegistrationText.Length == 0, shape + " host: " + built.RegistrationText);
    }
}
