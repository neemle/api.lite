using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

using Compiled = (System.Type Host, System.Type Controller, string Source);

namespace Neemle.ApiLite.Tests;

public class ConfiguredMapArrayBindingTests
{
    private const string ScalarValuesClaim = "Values are scalars: string, number, boolean, or null for unset.";

    private const string ScalarOrArrayValuesClaim =
        "Values are scalars \u2014 string, number, boolean, or null for unset \u2014 or a flat array of strings "
        + "for a key whose configured type is a string array.";

    private static readonly Guid Item = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static readonly Guid Caller = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static readonly Guid TokenId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    [Fact(DisplayName = "an opted-in container binds a flat string array through the GENERATED wrapper and "
                        + "hands the action a sequence, beside the scalars it always bound")]
    public void The_opted_wrapper_binds_an_array_to_a_sequence()
    {
        var seen = Ok(Opted, Args("""{"labels":["one","two"],"name":"text"}"""));

        Assert.Equal("labels=[one,two]<2>|name=String:text", seen);
    }

    [Fact(DisplayName = "an opted-in container binds an EMPTY array to an EMPTY sequence through the generated "
                        + "wrapper, so the key survives to the shape rules rather than being removed as unset")]
    public void The_opted_wrapper_binds_an_empty_array_to_an_empty_sequence()
    {
        var seen = Ok(Opted, Args("""{"labels":[]}"""));

        Assert.Equal("labels=[]<0>", seen);
    }

    [Fact(DisplayName = "an opted-in array carrying a non-string element is refused by the generated "
                        + "wrapper in the element clause, and the action is never reached")]
    public void The_opted_wrapper_refuses_an_array_with_a_non_string_element()
    {
        var before = Calls(Opted);
        var refusal = Error(Opted, Args("""{"labels":["one",2]}"""));

        Assert.Contains("'fields.labels' is an array carrying a number element", refusal, StringComparison.Ordinal);
        Assert.Equal(before, Calls(Opted));
    }

    [Fact(DisplayName = "a container with the BARE marker still refuses every array through the generated "
                        + "wrapper, in the non-scalar sentence this server already used")]
    public void The_unopted_wrapper_still_refuses_an_array()
    {
        var before = Calls(Unopted);
        var refusal = Error(Unopted, Args("""{"labels":["one"]}"""));

        Assert.Equal(
            McpArgumentValidation.MapValueRefusal(["'fields.labels' is an array"]),
            refusal);
        Assert.Equal(before, Calls(Unopted));
    }

    [Fact(DisplayName = "a container with the bare marker still binds scalars through the generated wrapper, so "
                        + "the unopted path is selected rather than merely refused")]
    public void The_unopted_wrapper_still_binds_scalars()
    {
        var seen = Ok(Unopted, Args("""{"name":"text","size":3,"on":true}"""));

        Assert.Equal("name=String:text|on=Boolean:True|size=Double:3", seen);
    }

    [Fact(DisplayName = "the opt-in reaches the RUNTIME argument contract through the generated catalogue, which "
                        + "is the projection the pre-dispatch validators read")]
    public void The_generated_catalogue_carries_the_opt_in_into_the_runtime_contract()
    {
        Assert.True(Contract(Opted).AllowsStringArrayValues);
        Assert.False(Contract(Unopted).AllowsStringArrayValues);
        Assert.Equal(McpArgumentValidation.TypeObject, Contract(Opted).DeclaredType);
        Assert.Equal(McpArgumentValidation.TypeObject, Contract(Unopted).DeclaredType);
    }

    [Fact(DisplayName = "the PRE-DISPATCH door reads the same generated flag as the binder, so an array "
                        + "the wrapper binds is not refused before it and vice versa")]
    public void Both_doors_read_one_generated_flag()
    {
        var arguments = Args("""{"labels":["one","two"]}""");

        Assert.Null(PreDispatch(Opted, arguments));
        Assert.Equal(
            "Tool 'thing.update': " + McpArgumentValidation.MapValueRefusal(["'fields.labels' is an array"]),
            PreDispatch(Unopted, arguments));
    }

    [Fact(DisplayName = "the generator SELECTS the configured parser for an opted-in container and leaves the "
                        + "original entry point on every other marked container")]
    public void The_generator_selects_the_parser_from_the_marker()
    {
        Assert.Contains(
            "global::Neemle.ApiLite.McpArgs.TryConfiguredMap(__a, \"fields\", true, out var",
            Opted.Source, StringComparison.Ordinal);
        Assert.DoesNotContain("TryScalarMap(__a, \"fields\"", Opted.Source, StringComparison.Ordinal);

        Assert.Contains(
            "global::Neemle.ApiLite.McpArgs.TryScalarMap(__a, \"fields\", out var",
            Unopted.Source, StringComparison.Ordinal);
        Assert.DoesNotContain("TryConfiguredMap", Unopted.Source, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the generated catalogue entry names the opt-in for an opted-in container and names it "
                        + "for no other, so nothing else published is widened")]
    public void The_generated_catalogue_entry_names_the_opt_in_only_where_it_is_declared()
    {
        Assert.Contains("AllowsStringArrayValues: true", Opted.Source, StringComparison.Ordinal);
        Assert.DoesNotContain("AllowsStringArrayValues", Unopted.Source, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the published inputSchema node for an opted-in container carries the widened value "
                        + "union that the one-point reader declares")]
    public void The_published_node_carries_the_widened_union()
    {
        Assert.Contains(
            ProjectShapedContainer.ScalarOrArrayValues.Replace("\"", "\\\"", StringComparison.Ordinal),
            Opted.Source, StringComparison.Ordinal);
        Assert.Contains(
            ProjectShapedContainer.ScalarValues.Replace("\"", "\\\"", StringComparison.Ordinal),
            Unopted.Source, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the published node's description states what the RUNTIME admits: each host's "
                        + "values sentence agrees with the AllowsStringArrayValues its binder and its "
                        + "pre-dispatch door read, so no client is promised a shape this server refuses")]
    public void The_published_description_states_what_the_runtime_admits()
    {
        foreach (var (host, name) in new[] { (Opted, nameof(Opted)), (Unopted, nameof(Unopted)) })
        {
            var admits = Contract(host).AllowsStringArrayValues;
            var stated = admits ? ScalarOrArrayValuesClaim : ScalarValuesClaim;
            var other = admits ? ScalarValuesClaim : ScalarOrArrayValuesClaim;

            Assert.True(host.Source.Contains(stated, StringComparison.Ordinal),
                $"the {name} host's runtime contract admits string arrays: {admits}, and the node it "
                + "publishes carries no sentence stating that admission");
            Assert.False(host.Source.Contains(other, StringComparison.Ordinal),
                $"the {name} host's runtime contract admits string arrays: {admits}, and the node it "
                + "publishes also carries the sentence stating the opposite admission");
        }
    }

    private static string Args(string fields) =>
        "{\"id\":\"" + Item + "\",\"" + Container + "\":" + fields + "}";

    private static string? PreDispatch(Compiled compiled, string argumentsJson)
    {
        using var doc = JsonDocument.Parse(argumentsJson);
        return McpArgumentValidation.ValidateMapArguments(Tool, Contracts(compiled), doc.RootElement);
    }

    private static McpArgumentValidation.McpArgumentContract Contract(Compiled compiled) =>
        Contracts(compiled)[Container];

    private static IReadOnlyDictionary<string, McpArgumentValidation.McpArgumentContract> Contracts(
        Compiled compiled)
    {
        var declared = compiled.Host.GetMethod(
            "GeneratedCatalogue", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(declared);

        var catalogue = (IReadOnlyList<McpToolSpec>)declared!.Invoke(null, null)!;
        var published = catalogue
            .Where(x => string.Equals(x.Name, Tool, StringComparison.Ordinal))
            .ToList();
        Assert.Single(published);

        var contracts = McpArgumentValidation.Contracts(published[0]);
        Assert.True(contracts.ContainsKey(Container),
            $"the generated catalogue publishes no '{Container}' argument, so every verdict here is vacuous");
        return contracts;
    }

    private static int Calls(Compiled compiled) =>
        (int)compiled.Controller.GetField("Calls")!.GetValue(null)!;

    private static string Ok(Compiled compiled, string argumentsJson)
    {
        var wire = Call(compiled, argumentsJson);
        using var doc = JsonDocument.Parse(wire);
        var result = doc.RootElement.GetProperty("result");
        Assert.False(result.TryGetProperty("isError", out _), $"expected an OK answer, got: {wire}");
        return result.GetProperty("content")[0].GetProperty("text").GetString()!;
    }

    private static string Error(Compiled compiled, string argumentsJson)
    {
        var wire = Call(compiled, argumentsJson);
        using var doc = JsonDocument.Parse(wire);
        var result = doc.RootElement.GetProperty("result");
        Assert.True(result.TryGetProperty("isError", out var flag) && flag.GetBoolean(),
            $"expected a refusal, got: {wire}");
        return result.GetProperty("content")[0].GetProperty("text").GetString()!;
    }

    private static string Call(Compiled compiled, string argumentsJson)
    {
        using var doc = JsonDocument.Parse(argumentsJson);

        var pat = new Pat { Id = TokenId, UserId = Caller, Name = "the calling token" };
        var host = Activator.CreateInstance(compiled.Host)!;
        var run = compiled.Host.GetMethod("Run", BindingFlags.Public | BindingFlags.Instance)!;

        var invoked = run.Invoke(host, [Tool, null, pat, "1", Caller, doc.RootElement]);
        Assert.True(invoked is Task<string>,
            $"the generated dispatcher did not route '{Tool}' to a wrapper at all");
        return ((Task<string>)invoked!).GetAwaiter().GetResult();
    }

    private const string Tool = "thing.update";

    private const string Container = "fields";

    private static Compiled Opted => OptedHost.Value;

    private static Compiled Unopted => UnoptedHost.Value;

    private static readonly Lazy<Compiled> OptedHost = new(
        () => Build("OptedFixture", "[property: McpProjectShaped(AllowsStringArrayValues = true)]"),
        isThreadSafe: true);

    private static readonly Lazy<Compiled> UnoptedHost = new(
        () => Build("UnoptedFixture", "[property: McpProjectShaped]"),
        isThreadSafe: true);

    private static Compiled Build(string space, string marker)
    {
        var source = FixtureTemplate
            .Replace("{SPACE}", space, StringComparison.Ordinal)
            .Replace("{MARKER}", marker, StringComparison.Ordinal);

        var (withWrappers, produced, _) = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(space, source, GeneratorCompileHarness.ShippedReferences(), uniqueName: false),
            new McpToolGenerator());

        Assert.True(produced.All(d => d.Severity != DiagnosticSeverity.Error),
            "the generator refused this fixture, so nothing below could execute: "
            + string.Join(" | ", produced.Select(d => d.Id + ":" + d.GetMessage())));

        var generated = string.Concat(withWrappers.SyntaxTrees
            .Where(t => t.FilePath.EndsWith("ApiLite.McpTools.g.cs", StringComparison.Ordinal))
            .Select(t => t.ToString()));
        Assert.False(string.IsNullOrWhiteSpace(generated), "the generator emitted no ApiLite.McpTools.g.cs");

        using var image = new MemoryStream();
        var emitted = withWrappers.Emit(image);
        Assert.True(emitted.Success,
            "the fixture and its GENERATED wrapper did not compile together, so the wrapper under test is not "
            + "runnable code — a catalogue entry naming an argument member the shipped spec does not declare "
            + "lands here: "
            + string.Join(" | ", emitted.Diagnostics
                .Where(d => d.Severity == DiagnosticSeverity.Error)
                .Select(d => d.Id + ":" + d.GetMessage())));

        var assembly = Assembly.Load(image.ToArray());
        return (assembly.GetType(space + ".FixtureHost")!, assembly.GetType(space + ".ThingController")!, generated);
    }

    private static readonly string FixtureTemplate = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace {SPACE}
        {
            public sealed class Thing
            {
                public Guid Id { get; set; }
                public string Seen { get; set; } = "";
            }

            public sealed record ThingFields(
                {MARKER}
                IReadOnlyDictionary<string, object?>? Fields);

            public static class ThingView
            {
                public static string Render(Thing thing) => thing.Seen;
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class ThingJson { }

            public sealed class ThingController
            {
                public static int Calls;

                [McpAccountScope(McpAccountScopeClass.AccountFree, Reason = "fixture")]
                [McpTool("thing.update",
                    Description = "update one thing",
                    Mask = "Thing not found or access denied",
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> Update(
                    [CurrentUser] Guid userId,
                    Guid id,
                    ThingFields configured)
                {
                    Calls++;
                    return Task.FromResult(
                        Outcome<Thing>.Ok(new Thing { Id = id, Seen = Describe(configured.Fields) }));
                }

                private static string Describe(IReadOnlyDictionary<string, object?>? fields)
                {
                    if (fields is null) return "absent";
                    var parts = new List<string>();
                    foreach (var key in fields.Keys.OrderBy(k => k, StringComparer.Ordinal))
                    {
                        var value = fields[key];
                        if (value is null) { parts.Add(key + "=null"); continue; }
                        if (value is IReadOnlyList<string> list)
                        {
                            parts.Add(key + "=[" + string.Join(",", list) + "]<" + list.Count + ">");
                            continue;
                        }
                        parts.Add(key + "=" + value.GetType().Name + ":" + value);
                    }
                    return string.Join("|", parts);
                }
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public System.Threading.Tasks.Task<string?> AdmitAccount(System.IServiceProvider sp, string rpcId, System.Guid userId, Neemle.ApiLite.McpAccountScopeClass scope, string? workspaceArg, string? projectArg, string? kind, string? idValue) =>
                    System.Threading.Tasks.Task.FromResult<string?>(null);

                public FixtureHost() { }

                public Task Audit(
                    Pat pat, Guid workspaceId, Guid projectId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;

                public Task<string>? Run(
                    string name, IServiceProvider scope, Pat pat, string id, Guid userId,
                    System.Text.Json.JsonElement arguments) =>
                    GeneratedTool(name, scope, pat, id, userId, arguments);

                private sealed record Arg(
                    string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);

                private static Arg Req(string n, string? hint = null) => new(n, "string", true, hint);

                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("other.tool", "a tool this fixture does not generate", [Req("id")]),
                };
            }
        }
        """;
}
