using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// The declaration the McpTool matrix tests change one thing of: a controller with one [McpTool] action, a host and the
// stubs of the runtime types the generator reads by name, written out so the whole input of a row is in one place.
// Named() lists the attribute's named arguments with the baseline ones, Source() fills the template, Run() runs the
// generator and keeps the diagnostics.
internal static class McpToolFixture
{
    internal static readonly (string Key, string Value)[] Defaults =
    [
        ("Description", "\"read one thing\""), ("Mask", "\"Thing not found\""), ("View", "typeof(ThingView)"),
        ("Serialized", "typeof(ThingJson)"),
    ];

    internal static string Named(params (string Key, string? Value)[] overrides)
    {
        var merged = Defaults.ToDictionary(d => d.Key, d => (string?)d.Value);
        foreach (var (key, value) in overrides) merged[key] = value;
        return string.Concat(
            merged.Where(m => m.Value is not null).Select(m => $",\n                    {m.Key} = {m.Value}"));
    }

    internal static string Source(
        string named, string parameters = "Guid id, string? title", string ret = "Neemle.ApiLite.Outcome<Thing>",
        string tool = "thing.read", string host = "", string? wire = null, string? args = null, string? core = null,
        string? tools = null, string second = "", string ctor = "",
        string body = "=> throw new NotImplementedException();", string asynchronous = "",
        string hostAccess = "public", string? returnType = null) =>
        Template
            .Replace("{RETTYPE}", returnType ?? $"Task<{ret}>", StringComparison.Ordinal)
            .Replace("{HOSTACCESS}", hostAccess, StringComparison.Ordinal)
            .Replace("{BODY}", body, StringComparison.Ordinal)
            .Replace("{ASYNC}", asynchronous, StringComparison.Ordinal)
            .Replace("{CTOR}", ctor, StringComparison.Ordinal)
            .Replace("{WIRE}", wire ?? WireBlock, StringComparison.Ordinal)
            .Replace("{ARGS}", args ?? ArgsBlock, StringComparison.Ordinal)
            .Replace("{CORE}", core ?? CoreBlock, StringComparison.Ordinal)
            .Replace("{TOOLS}", tools ?? ToolsBlock, StringComparison.Ordinal)
            .Replace("{SECOND}", second, StringComparison.Ordinal)
            .Replace("{NAMED}", named, StringComparison.Ordinal)
            .Replace("{PARAMS}", parameters, StringComparison.Ordinal)
            .Replace("{RET}", ret, StringComparison.Ordinal)
            .Replace("{TOOL}", tool, StringComparison.Ordinal)
            .Replace("{HOST}", host, StringComparison.Ordinal);

    // The no-model form (APIL-192) of a source Source() built: the host declares no model and the tool carries no
    // [McpTenancy], so the generator takes the Free form (the Legacy form needs the attribute on the tool). The one line
    // of the template that holds it is removed; declarations, when given, is inserted after the template's using lines:
    // it holds assembly attributes (and the using directives they need), which must precede every type. Source() itself
    // is unchanged, so every existing caller keeps its text.
    internal static string NoModel(string source, string declarations = "")
    {
        const string tenancy = "        [McpTenancy(McpTenancyClass.TenantFree, Reason = \"fixture\")]\n";
        const string usings = "using Neemle.ApiLite;\n";
        var at = source.IndexOf(tenancy, StringComparison.Ordinal);
        Assert.True(at >= 0, "the template's [McpTenancy] line is not in the source");
        var without = source.Remove(at, tenancy.Length);
        var after = without.IndexOf(usings, StringComparison.Ordinal);
        Assert.True(after >= 0, "the template's using lines are not in the source");
        return without.Insert(after + usings.Length, declarations);
    }

    internal static Diagnostic[] Run(string source, params (string Key, string Value)[] properties)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "McpRefusal", source, GeneratorCompileHarness.FrameworkReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var run = GeneratorCompileHarness.Run(
            compilation, new BuildProperties(properties.ToDictionary(p => "build_property." + p.Key, p => p.Value)),
            new McpToolGenerator());
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        return [.. run.Diagnostics.Where(d => d.Id.StartsWith("APILITE", StringComparison.Ordinal))];
    }

    // "Key = value, Key = value" at the top level, the way an attribute lists its named arguments.
    internal static (string Key, string? Value)[] Parse(string overrides)
    {
        if (overrides.Length == 0) return [];
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        var quoted = false;
        for (var i = 0; i < overrides.Length; i++)
        {
            var ch = overrides[i];
            if (ch == '"' && (i == 0 || overrides[i - 1] != '\\')) quoted = !quoted;
            if (quoted) continue;
            if (ch is '{' or '(' or '[') depth++;
            if (ch is '}' or ')' or ']') depth--;
            if (ch == ',' && depth == 0)
            {
                parts.Add(overrides[start..i]);
                start = i + 1;
            }
        }
        parts.Add(overrides[start..]);
        return [.. parts.Select(p =>
        {
            var eq = p.IndexOf('=', StringComparison.Ordinal);
            var value = p[(eq + 1)..].Trim();
            return (p[..eq].Trim(), value == "null" ? null : (string?)value);
        })];
    }

    internal const string WireBlock = """
            public static class McpWire
            {
                public static string ToolError(string id, string message, string? structured = null) => "";
                public static string ToolText(string id, string message, string? structured = null) => "";
                public static string BuildToolErrorEnvelope(OutcomeErrorKind kind, string message) => "";
            }
        """;

    internal const string ArgsBlock = """
            public static class McpArgs
            {
                public static Guid? GidN(object a, string name) => null;
                public static string? Str(object a, string name) => null;
                public static string Echo(string? text) => text ?? "";
                public static int? IntN(object a, string name) => null;
                public static double? DblN(object a, string name) => null;
                public static bool? BoolN(object a, string name) => null;
                public static object? ValueN(object a, string name) => null;
                public static bool TryDate(object a, string name, out DateTime? value, out string error)
                {
                    value = null;
                    error = "";
                    return true;
                }
                public static bool TryShapeSet<T>(object a, string name, out T[]? value, out string error)
                {
                    value = null;
                    error = "";
                    return true;
                }
                public static bool TryShapeSetAt<T>(
                    object a, string name, string path, object reader, out T[]? value, out string error)
                {
                    value = null;
                    error = "";
                    return true;
                }
                public static string ShapeMemberUnreadable(string path, string argument, string expected) => "";
                public static bool TryStrSet(object a, string name, out string[]? value, out string error)
                {
                    value = null;
                    error = "";
                    return true;
                }
                public static bool TryGuidSetIgnoringUnreadable(
                    object a, string name, out Guid[]? value, out string error)
                {
                    value = null;
                    error = "";
                    return true;
                }
            }
        """;

    internal const string CoreBlock = """
                public Task<string?> AdmitTenancy(
                    IServiceProvider sp, string rpcId, Guid userId, McpTenancyClass scope, string? tenantArg,
                    string? scopeArg, string? kind, string? idValue) => Task.FromResult<string?>(null);

                public FixtureHost() { }

                public Task Audit(
                    object token, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;
                public void Stamp(Guid tenantId, Guid scopeId) { }
        """;

    internal const string ToolsBlock = """
                private sealed record Arg(string Name, string Type, bool Required, string? Hint = null);
                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("other.tool", "a tool this fixture does not generate", [new Arg("id", "string", true)]),
                };
        """;

    internal const string Template = """"
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Neemle.ApiLite
        {
            public enum McpTenancyClass { Bound, Resolved, TenantFree }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class McpTenancyAttribute(McpTenancyClass scope) : Attribute
            {
                public McpTenancyClass Scope { get; } = scope;
                public string Reason { get; set; } = "";
            }

            [AttributeUsage(AttributeTargets.Class)]
            public sealed class McpToolHostAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class McpDenialRowsAttribute(params string[] entities) : Attribute { }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class McpToolAttribute : Attribute
            {
                public McpToolAttribute(string tool) { Tool = tool; }
                public string Tool { get; }
                public string Description { get; set; } = "";
                public string Mask { get; set; } = "";
                public string EntryMask { get; set; } = "";
                public string[] PublishedRefusals { get; set; } = new string[0];
                public Type? View { get; set; }
                public Type? Serialized { get; set; }
                public string Render { get; set; } = "Render";
                public string Structured { get; set; } = "";
                public string StampFrom { get; set; } = "";
                public string Audit { get; set; } = "";
                public string[] Arguments { get; set; } = new string[0];
                public string[] AliasHints { get; set; } = new string[0];
                public string[] Required { get; set; } = new string[0];
                public string[] RequiredGroups { get; set; } = new string[0];
                public string[] Malformed { get; set; } = new string[0];
                public string AuditDenial { get; set; } = "";
                public string DenialTenant { get; set; } = "";
                public string[] DenialFacts { get; set; } = new string[0];
            }

            [AttributeUsage(AttributeTargets.Class)]
            public sealed class McpEnvelopeAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Parameter)]
            public sealed class CurrentUserAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Parameter)]
            public sealed class CurrentPatAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Parameter)]
            public sealed class ApiParamAttribute(string description) : Attribute { }

            public sealed class Outcome<T>
            {
                public static Outcome<T> NotFound(string message) => new();
                public static Outcome<T> Forbidden(string message) => new();
                public static Outcome<T> Fail(string message) => new();
                public static Outcome<T> Ok(T value) => new();
            }

            public enum OutcomeErrorKind { Validation, Forbidden, NotFound, Conflict }

            {WIRE}

            public readonly record struct McpToolArgumentSpec(
                string Name, string Type, bool Required, string? Hint, bool AcceptsBareString = false,
                System.Collections.Generic.IReadOnlyList<string>? SatisfiedBy = null);

            public readonly record struct McpToolSpec(
                string Name, string Description, System.Collections.Generic.IReadOnlyList<McpToolArgumentSpec> Args);

            {ARGS}
        }

        namespace Neemle.ApiLite.Validation
        {
            [AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
            public sealed class RequiredAttribute : Attribute { }
        }

        namespace Neemle.JsonLite
        {
            public readonly struct JsonLiteValue { }
        }

        namespace MatrixFixture
        {
            public sealed record Owner(Guid Id);
            public sealed record Thing(Guid Id, Guid TenantId, Guid ScopeId, Owner Owner);
            public sealed record Patch(string? Title, Thing Nested);
            public sealed record Payload(string Name);
            public sealed record NoId(Guid TenantId, Guid ScopeId);
            public sealed record Checked([property: Neemle.ApiLite.Validation.Required] string? Name);
            [McpEnvelope] public sealed record EmptyEnv();

            public static class ThingView
            {
                public static string Render(Thing thing) => "";
                public static string Render(EmptyEnv value) => "";
                public static string Render(NoId value) => "";
                public static string Raw(Thing thing) => "";
                public static int Count(Thing thing) => 0;
                public static Payload Typed(Thing thing) => new("");
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class ThingJson { }

            public sealed class Unregistered { }

            public sealed class ThingController
            {
                {CTOR}
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("{TOOL}"{NAMED})]
                public {ASYNC}{RETTYPE} Read([CurrentUser] Guid userId, {PARAMS}) {BODY}
            }

            {SECOND}

            [McpToolHost]
            {HOSTACCESS} partial class FixtureHost
            {
                {CORE}
                {HOST}

                {TOOLS}
            }
        }
        """";
}
