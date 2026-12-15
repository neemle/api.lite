using System.Reflection;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class GeneratorLargeInputTests
{
    private const string Named = "Description = \"d\", Mask = \"Masked\", " + ModelMcpRun.Tool;

    private static string Each(int count, Func<int, string> item, string between = "") =>
        string.Join(between, Enumerable.Range(0, count).Select(item));

    private static string Texts(int count, string prefix) => Each(count, i => $"\"{prefix}{i}\"", ", ");

    private static string Refusing(int count) => $$"""
        public class R
        {
            [Authorize]
            [McpTool("r.run", {{Named}}, PublishedRefusals = [{{Texts(count, "r")}}])]
            public Task<Outcome<Thing>> Run(string code) => Task.FromResult(Outcome<Thing>.NotFound(code));
        }
        """;

    private static string Aliased(int count) => $$"""
        public class A
        {
            [Authorize]
            [McpTool("a.run", {{Named}}, Arguments = ["id = {{Each(count, i => "a" + i, " | ")}}"])]
            public Task<Outcome<Thing>> Run(Guid id) =>
                Task.FromResult(Outcome<Thing>.Ok(new Thing(id, id.ToString())));
        }
        """;

    private static string Guarded(int count) => $$"""
        public class G
        {
            {{Each(count, i => $"[Authorize] [McpTool(\"t.{i}\", {Named})] public Task<Outcome<Thing>> R{i}() "
                + "=> Act.Run();\n")}}
            [McpTool("t.public", {{Named}})]
            public Task<Outcome<Thing>> Open() => Act.Run();
        }
        """;

    [Fact(DisplayName = "[SEC][APIL-199] a host of a thousand authenticated tools builds and asks authentication of "
        + "the first, the middle and the last")]
    public void A_thousand_authenticated_tools_ask_authentication()
    {
        var built = ModelMcpRun.Compile(ModelMcpRun.Free(Guarded(1000)), loaded: true);
        var host = built.Registration.Create(new ServiceCollection().BuildServiceProvider());
        var ask = host.GetType().GetMethod("RequiresAuthentication", BindingFlags.Instance | BindingFlags.NonPublic)!;

        bool Asks(string tool) => (bool)ask.Invoke(host, [tool])!;

        Assert.Equal(
            (true, true, true, false, false),
            (Asks("t.0"), Asks("t.549"), Asks("t.999"), Asks("t.public"), Asks("t.unknown")));
    }

    [Fact(DisplayName = "[APIL-199] a tool of three hundred published refusals passes each through and masks another")]
    public void Three_hundred_published_refusals_build_and_answer()
    {
        var session = new ModelMcpRun.Session(ModelMcpRun.Compile(ModelMcpRun.Free(Refusing(300)), loaded: true));

        foreach (var code in new[] { "r0", "r150", "r299" })
        {
            var answer = session.Call("r.run", $$"""{"code":"{{code}}"}""");
            Assert.Equal((true, code, "notFound"), (answer.IsError, answer.Text, answer.Kind));
        }

        var masked = session.Call("r.run", """{"code":"secret"}""");
        Assert.Equal((true, "Masked", null), (masked.IsError, masked.Text, masked.Kind));
    }

    [Fact(DisplayName = "[APIL-199] a parameter of three hundred spellings is read from each of them")]
    public void Three_hundred_argument_aliases_build_and_read()
    {
        var session = new ModelMcpRun.Session(ModelMcpRun.Compile(ModelMcpRun.Free(Aliased(300)), loaded: true));
        var id = Guid.NewGuid().ToString();

        foreach (var spelling in new[] { "a0", "a150", "a299" })
        {
            var answer = session.Call("a.run", $$"""{"{{spelling}}":"{{id}}"}""");
            Assert.Equal((false, id), (answer.IsError, answer.Text));
        }

        Assert.True(session.Call("a.run", "{}").IsError);
    }

    [Fact(DisplayName = "[SEC][APIL-199] the package makes a failed generator fail the build unless the project "
        + "allows it")]
    public void The_package_targets_make_a_generator_failure_an_error()
    {
        var targets = XDocument.Load(
            LibraryTree.Path("src", "Neemle.ApiLite", "assets", "Neemle.ApiLite.targets"));

        var errors = Assert.Single(targets.Descendants("WarningsAsErrors"));

        Assert.Equal("$(WarningsAsErrors);CS8785", errors.Value);
        Assert.Equal("'$(ApiLiteAllowGeneratorFailure)' != 'true'", (string?)errors.Attribute("Condition"));
        Assert.Null(errors.Parent!.Attribute("Condition"));
    }

    private static CsPattern[] Patterns(int count) =>
        [.. Enumerable.Range(0, count).Select(i => Cs.ConstantPattern(Cs.Literal("p" + i)))];

    private static CsExpression[] Reads(int count) =>
        [.. Enumerable.Range(0, count).Select(i => Cs.Id("r" + i))];

    [Fact(DisplayName = "[APIL-199] thirty-two alternatives are joined as before and thirty-three as a balanced tree")]
    public void The_balanced_tree_starts_above_thirty_two_operands()
    {
        CsExpression Chain(int count) => Reads(count).Reverse()
            .Aggregate((right, left) => Cs.Binary(CsOperator.Coalesce, left, right));

        Assert.Equal(Patterns(32).Aggregate(Cs.OrPattern), McpToolEmit.AnyOf(Patterns(32)));
        Assert.NotEqual(Patterns(33).Aggregate(Cs.OrPattern), McpToolEmit.AnyOf(Patterns(33)));
        Assert.Equal(Chain(32), McpToolEmit.FirstOf(Reads(32)));
        Assert.NotEqual(Chain(33), McpToolEmit.FirstOf(Reads(33)));
    }

    private static string Tool(string attributes, string parameters, string named = "") => $$"""
        public class L
        {
            [Authorize] {{attributes}}
            [McpTool("l.run", {{Named}}{{named}})]
            public Task<Outcome<Thing>> Run({{parameters}}) => Act.Run();
        }
        """;

    private static readonly string Echoes = Each(600, _ => "{title}", " ");

    private static readonly Dictionary<string, Func<string>> Free = new(StringComparer.Ordinal)
    {
        ["mask echoes"] = () => $$"""
            public class E
            {
                [Authorize]
                [McpTool("e.run", Description = "d", Mask = "No {{Echoes}}", {{ModelMcpRun.Tool}})]
                public Task<Outcome<Thing>> Run(string? title) => Act.Run();
            }
            """,
        ["mask alternatives"] = () => $$"""
            public class E
            {
                [Authorize]
                [McpTool("e.run", Description = "d", Mask = "No {{{Each(300, i => "p" + i, "|")}}}",
                    {{ModelMcpRun.Tool}})]
                public Task<Outcome<Thing>> Run({{Each(300, i => "string? p" + i, ", ")}}) => Act.Run();
            }
            """,
        ["arguments"] = () => Tool("", Each(300, i => "string p" + i, ", ")),
        ["required names"] = () => Tool(
            "", Each(300, i => "string? p" + i, ", "), $", Required = [{Texts(300, "p")}]"),
        ["argument groups"] = () => Tool(
            "", "string? p", $", Arguments = [\"p = {Each(200, i => "p" + i, " | ")}\"], "
            + $"RequiredGroups = [\"{Each(200, i => "p" + i, "|")}\"]"),
        ["malformed literals"] = () => Tool(
            "", Each(300, i => "Guid p" + i, ", "),
            $", Malformed = [{Each(300, i => $"\"p{i}=bad {i}\"", ", ")}]"),
        ["alias hints"] = () => Tool(
            "", "Guid id",
            $", Arguments = [\"id = {Each(200, i => "a" + i, " | ")}\"], AliasHints = ["
            + Each(200, i => $"\"a{i}=hint {i}\"", ", ") + "]"),
        ["body members"] = () => $"public sealed record Body({Each(300, i => "string M" + i, ", ")});\n"
            + Tool("", "Body body"),
        ["many tools"] = () => "public class M {\n" + Each(
            600, i => $"[McpTool(\"m.{i}\", {Named})] public Task<Outcome<Thing>> R{i}() => Act.Run();\n") + "}",
        ["many actions"] = () => "[ApiController(\"m\")] public class C {\n" + Each(
            600, i => $"[Authorize] [RequirePermission(\"p{i}\")] [Get(\"x{i}\")] "
                + $"public Task<Outcome<Thing>> R{i}() => Act.Run();\n") + "}",
        ["route tokens"] = () => "[ApiController(\"m\")] public class C { [Get(\""
            + Each(120, i => "{p" + i + "}", "/") + "\")] public Task<Outcome<Thing>> R("
            + Each(120, i => "Guid p" + i, ", ") + ") => Act.Run(); }",
        ["enum values"] = () => $"public enum Big {{ {Each(2000, i => "V" + i, ", ")} }}\n"
            + "[ApiController(\"m\")] public class C { [Get(\"v\")] public Task<Outcome<Thing>> "
            + "R([ApiParam(\"v {values}\", ValuesFrom = typeof(Big))] string v) => Act.Run(); }",
    };

    public static TheoryData<string> FreeCases() => [.. Free.Keys];

    private static string Scoped(int count) => Tool(
        "[RequirePermission(\"p\")] " + Each(
            count, i => $"[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"a{i}\")] "),
        Each(count, i => "Guid a" + i, ", "));

    private static string Chained(int count) =>
        "[assembly: ApiLiteModel(\"m0\", typeof(Guid), typeof(MmAccess), Reach = \"CanAccessTenant\")]\n"
        + Each(count, i => $"[assembly: ApiLiteModel(\"m{i + 1}\", typeof(Guid), typeof(MmAccess), "
            + $"Reach = \"CanAccessTenant\", Parent = \"m{i}\", ParentOf = \"ScopeTenantId\")]\n");

    private static readonly Dictionary<string, Func<string>> Declared = new(StringComparer.Ordinal)
    {
        ["access declarations"] = () => ModelMcpHosts.Source(Scoped(200)),
        ["model chain"] = () => ModelMcpRun.Source(
            Tool(
                "[McpAccess(McpAccessClass.Bound, Model = \"m150\", Arg = \"m150\")] [RequirePermission(\"p\")]",
                "Guid m150"),
            Chained(150), ModelMcpHosts.Types),
    };

    public static TheoryData<string> DeclaredCases() => [.. Declared.Keys];

    private static void Builds(string source)
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.UnitTests.dll" }
                .Select(f => Path.Combine(AppContext.BaseDirectory, f)));
        var compilation = GeneratorCompileHarness.Compile("Large", source, references);

        var run = GeneratorCompileHarness.Run(
            compilation, new ApiGenerator(), new McpToolGenerator(), new OpenApiGenerator(),
            new ValidationGenerator(), new RegistrationGenerator(), new JsonCodecGenerator(),
            new SeenMembersGenerator());

        Assert.All(run.Result.Results, result => Assert.Null(result.Exception));
        Assert.DoesNotContain(run.Diagnostics, d => d.Id is "CS8785" or "GEN001");
        Assert.Empty(run.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(run.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Theory(DisplayName = "[APIL-199] no generator fails on a long list of a tool, an action or a type")]
    [MemberData(nameof(FreeCases))]
    public void A_long_list_builds(string name) => Builds(ModelMcpRun.Free(Free[name]()));

    [Theory(DisplayName = "[APIL-199] no generator fails on a long list of access declarations or of models")]
    [MemberData(nameof(DeclaredCases))]
    public void A_long_declared_list_builds(string name) => Builds(Declared[name]());
}
