using System;
using System.IO;
using System.Linq;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;
using static Neemle.ApiLite.Tests.GeneratedText;

namespace Neemle.ApiLite.Tests;

public class PublishedRefusalTests
{
    private const string ReadOnly = "Read-only access — writes are not permitted";
    private const string Strategic = "Special parcel types require the parcel.special permission";
    private const string Mask = "Thing not found or access denied";

    [Fact(DisplayName = "a declared published refusal reaches the caller verbatim; everything else at that depth is masked")]
    public void A_published_refusal_is_handed_back_unchanged()
    {
        var body = Wrapper(Emit(Fixture(published: $", PublishedRefusals = [Denials.ReadOnly, Denials.Strategic]")));

        Assert.Contains(
            $"__e.Message is \"{ReadOnly}\" or \"{Strategic}\" ? __e.Message : \"{Mask}\"",
            body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "with nothing declared the refusal branch is the bare mask, so a new denial cannot leak by accretion")]
    public void Nothing_declared_means_everything_is_masked()
    {
        var body = Wrapper(Emit(Fixture()));

        Assert.Contains($"ToolError(__id, \"{Mask}\")", body, StringComparison.Ordinal);
        Assert.DoesNotContain(ReadOnly, body, StringComparison.Ordinal);
        Assert.DoesNotContain(Strategic, body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a published refusal carries the error envelope, and the mask standing beside it in the same expression carries none")]
    public void A_published_refusal_carries_the_error_envelope_and_the_mask_beside_it_does_not()
    {
        var body = Wrapper(Emit(Fixture(published: ", PublishedRefusals = [Denials.ReadOnly]")));

        var branch = body[body.IndexOf("__e.Message is", StringComparison.Ordinal)..];
        var refusal = Compact(branch[..(branch.IndexOf(';', StringComparison.Ordinal) + 1)]);

        Assert.Contains(
            Compact($"__e.Message is \"{ReadOnly}\" ? __e.Message : \"{Mask}\""),
            refusal, StringComparison.Ordinal);

        Assert.Contains(
            Compact($"__e.Message is \"{ReadOnly}\" ? global::Neemle.ApiLite.McpWire.BuildToolErrorEnvelope("
                + "__e.Kind, __e.Message) : null"),
            refusal, StringComparison.Ordinal);

        var masked = Wrapper(Emit(Fixture()));
        var maskedBranch = masked[masked.IndexOf("OutcomeErrorKind.NotFound", StringComparison.Ordinal)..];

        Assert.DoesNotContain(
            "BuildToolErrorEnvelope",
            maskedBranch[..maskedBranch.IndexOf(" : ", StringComparison.Ordinal)],
            StringComparison.Ordinal);
        Assert.Contains(
            $"ToolError(__id, \"{Mask}\")", masked, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "publishing the Mask itself fails the build, naming the tool and the literal")]
    public void Publishing_the_mask_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(published: $", PublishedRefusals = [\"{Mask}\"]")));

        Assert.Contains("thing.create", reported, StringComparison.Ordinal);
        Assert.Contains(Mask, reported, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "publishing the EntryMask fails the build, naming the tool and the literal")]
    public void Publishing_the_entry_mask_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(
            entryMask: ", EntryMask = Denials.ReadOnly",
            published: ", PublishedRefusals = [Denials.ReadOnly]")));

        Assert.Contains("thing.create", reported, StringComparison.Ordinal);
        Assert.Contains(ReadOnly, reported, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the same literal published twice fails the build, naming the tool and the literal")]
    public void A_duplicate_published_refusal_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(
            published: ", PublishedRefusals = [Denials.ReadOnly, Denials.ReadOnly]")));

        Assert.Contains("thing.create", reported, StringComparison.Ordinal);
        Assert.Contains(ReadOnly, reported, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a published refusal with no wording fails the build")]
    public void A_blank_published_refusal_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(published: ", PublishedRefusals = [\"  \"]")));

        Assert.Contains("thing.create", reported, StringComparison.Ordinal);
        Assert.Contains("no wording", reported, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a Malformed literal that repeats a published refusal fails the build, naming the tool")]
    public void A_malformed_literal_may_not_repeat_a_published_refusal()
    {
        var reported = Only(Diagnostics(Fixture(
            published: ", PublishedRefusals = [Denials.ReadOnly]",
            malformed: $", Malformed = [\"id = {ReadOnly}\"]")));

        Assert.Contains("thing.create", reported, StringComparison.Ordinal);
        Assert.Contains("PublishedRefusals", reported, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "publishing a literal the action cannot answer with fails the build, naming the tool and the literal")]
    public void An_unreachable_published_refusal_is_refused()
    {
        var reported = Only(Diagnostics(Fixture(
            published: ", PublishedRefusals = [\"Some other scope's denial\"]")));

        Assert.Contains("thing.create", reported, StringComparison.Ordinal);
        Assert.Contains("Some other scope's denial", reported, StringComparison.Ordinal);
        Assert.Contains(ReadOnly, reported, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a refusal the action picks between at RUNTIME is reachable through the helper that picks it")]
    public void A_runtime_chosen_pair_is_reachable_through_its_helper()
    {
        var body = Wrapper(Emit(Fixture(published: ", PublishedRefusals = [Denials.Strategic]")));

        Assert.Contains($"__e.Message is \"{Strategic}\" ? __e.Message", body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an action that forwards an outcome it did not build cannot have its refusals read, so nothing is refused")]
    public void A_forwarded_outcome_leaves_the_set_open()
    {
        var body = Wrapper(Emit(Fixture(
            tail: "if (id == Guid.Empty) return Neemle.ApiLite.Outcome<Thing>.Fail(await Store.Failure());",
            published: ", PublishedRefusals = [\"a literal only the service knows\"]")));

        Assert.Contains("__e.Message is \"a literal only the service knows\"", body, StringComparison.Ordinal);
    }

    private static string Wrapper(string generated)
    {
        var start = generated.IndexOf("Task<string> ThingCreateTool(", StringComparison.Ordinal);
        Assert.True(start >= 0, $"ThingCreateTool was not emitted at all:\n{generated}");
        var end = generated.IndexOf("Task<string> ", start + 1, StringComparison.Ordinal);
        return end < 0 ? generated[start..] : generated[start..end];
    }

    private static string Only(Diagnostic[] diagnostics)
    {
        var reported = diagnostics.Where(d => d.Id == "APILITE007").ToList();
        Assert.True(reported.Count == 1,
            $"expected exactly one APILITE007, got {reported.Count}: "
            + string.Join(" | ", diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        Assert.Equal(DiagnosticSeverity.Error, reported[0].Severity);
        return reported[0].GetMessage();
    }

    private static string Emit(string source)
    {
        var (diagnostics, generated) = Run(source);
        Assert.True(
            diagnostics.All(d => d.Severity != DiagnosticSeverity.Error),
            "the fixture must emit cleanly before its emitted text means anything: "
            + string.Join(" | ", diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        return generated;
    }

    private static Diagnostic[] Diagnostics(string source) => Run(source).Diagnostics;

    private static (Diagnostic[] Diagnostics, string Generated) Run(string source) =>
        GeneratorCompileHarness.Generate(Compile(source), "ApiLite.McpTools.g.cs", new McpToolGenerator());

    private static CSharpCompilation Compile(string source) =>
        GeneratorCompileHarness.Compile("FxPublished", source, FrameworkOnly);

    private static readonly MetadataReference[] FrameworkOnly = GeneratorCompileHarness.FrameworkReferences(systemTextJson: false);

    private static string Fixture(
        string entryMask = "",
        string published = "",
        string malformed = "",
        string tail = "") =>
        FixtureTemplate
            .Replace("{ENTRYMASK}", entryMask, StringComparison.Ordinal)
            .Replace("{PUBLISHED}", published, StringComparison.Ordinal)
            .Replace("{MALFORMED}", malformed, StringComparison.Ordinal)
            .Replace("{TAIL}", tail, StringComparison.Ordinal);

    private const string FixtureTemplate = """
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
                public string Kind { get; set; } = "";
                public string IdArg { get; set; } = "";
                public string Reason { get; set; } = "";
            }

            [AttributeUsage(AttributeTargets.Class)]
            public sealed class McpToolHostAttribute : Attribute { }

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
                public string[] Malformed { get; set; } = new string[0];
            }

            [AttributeUsage(AttributeTargets.Parameter)]
            public sealed class CurrentUserAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Parameter)]
            public sealed class CurrentPatAttribute : Attribute { }
        }

        namespace System.Text.Json.Serialization
        {
            [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
            public sealed class JsonSerializableAttribute : Attribute
            {
                public JsonSerializableAttribute(Type type) { Registered = type; }
                public Type Registered { get; }
            }
        }

        namespace Neemle.ApiLite
        {
            public enum OutcomeErrorKind { Validation, Forbidden, NotFound, Conflict }

            public sealed class OutcomeError
            {
                public OutcomeErrorKind Kind { get; set; }
                public string Message { get; set; } = "";
            }

            public readonly struct Outcome<T>
            {
                public T? Value { get; }
                public OutcomeError? Error { get; }
                public static Outcome<T> Ok(T value) => default;
                public static Outcome<T> Fail(OutcomeError error) => default;
                public static Outcome<T> Invalid(string message) => default;
                public static Outcome<T> Forbidden(string message) => default;
                public static Outcome<T> NotFound(string message) => default;
                public static Outcome<T> Conflict(string message) => default;
            }

            public static class McpWire
            {
                public static string ToolError(string id, string message, string? structured = null) => "";
                public static string ToolText(string id, string message, string? structured = null) => "";
                public static string BuildToolErrorEnvelope(OutcomeErrorKind kind, string message) => "";
            }

            public readonly record struct McpToolArgumentSpec(
                string Name, string Type, bool Required, string? Hint, bool AcceptsBareString = false,
                System.Collections.Generic.IReadOnlyList<string>? SatisfiedBy = null);

            public readonly record struct McpToolSpec(
                string Name, string Description, System.Collections.Generic.IReadOnlyList<McpToolArgumentSpec> Args);

            public static class McpArgs
            {
                public static System.Guid? GidN(object a, string name) => null;
                public static string? Str(object a, string name) => null;
            }
        }

        namespace Fx
        {
            public sealed class Token
            {
                public Guid Id { get; set; }
            }

            public static class Denials
            {
                public const string ReadOnly = "Read-only access — writes are not permitted";
                public const string Strategic = "Special parcel types require the parcel.special permission";
                public static string Write(bool businessLevel) => businessLevel ? Strategic : ReadOnly;
            }

            public sealed class Thing
            {
                public Guid Id { get; set; }
                public Guid TenantId { get; set; }
                public Guid ScopeId { get; set; }
            }

            public static class Store
            {
                public static Task<Thing?> Find(Guid id) => Task.FromResult<Thing?>(null);
                public static Task<bool> MayWrite(Guid userId, Thing thing) => Task.FromResult(true);
                public static Task<bool> IsBusinessLevel(Thing thing) => Task.FromResult(true);
                public static Task<Neemle.ApiLite.OutcomeError> Failure() => Task.FromResult(new Neemle.ApiLite.OutcomeError());
            }

            public static class ThingView
            {
                public static string Render(Thing thing) => "";
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class ThingJson { }

            public sealed class ThingController
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("thing.create",
                    Description = "create one thing",
                    Mask = "Thing not found or access denied"{ENTRYMASK}{PUBLISHED}{MALFORMED},
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson))]
                public async Task<Neemle.ApiLite.Outcome<Thing>> Create([CurrentUser] Guid userId, Guid id)
                {
                    var thing = await Store.Find(id);
                    if (thing is null) return Neemle.ApiLite.Outcome<Thing>.NotFound("Thing not found");
                    if (!await Store.MayWrite(userId, thing))
                        return Neemle.ApiLite.Outcome<Thing>.Forbidden(Denials.Write(await Store.IsBusinessLevel(thing)));
                    {TAIL}
                    return Neemle.ApiLite.Outcome<Thing>.Ok(thing);
                }
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public System.Threading.Tasks.Task<string?> AdmitTenancy(System.IServiceProvider sp, string rpcId, System.Guid userId, Neemle.ApiLite.McpTenancyClass scope, string? tenantArg, string? scopeArg, string? kind, string? idValue) =>
                    System.Threading.Tasks.Task.FromResult<string?>(null);

                public FixtureHost() { }

                public Task Audit(
                    Token token, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;
                public void Stamp(Guid tenantId, Guid scopeId) { }

                private sealed record Arg(string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);
                private static Arg Req(string n, string? hint = null) => new(n, "string", true, hint);

                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("other.tool", "a tool this fixture does not generate", [Req("id")]),
                };
            }
        }
        """;
}
