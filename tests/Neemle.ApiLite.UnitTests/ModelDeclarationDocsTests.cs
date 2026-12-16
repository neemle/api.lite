using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ModelDeclarationDocsTests
{
    private const string Migration = "docs/migration-model-declaration.md";

    private static readonly Regex OldWords = new("tenan|workspace", RegexOptions.IgnoreCase);

    private static string Read(string relative) => File.ReadAllText(LibraryTree.Path(relative.Split('/')));

    private static string[] Pages()
    {
        var root = LibraryTree.Root;
        return
        [
            "README.md",
            .. Directory.GetFiles(Path.Combine(root, "docs"), "*.md").Select(f => "docs/" + Path.GetFileName(f)),
            .. Directory.GetFiles(Path.Combine(root, "demo"), "*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".md", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
                .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
                .Where(f => !f.Contains("/obj/", StringComparison.Ordinal)
                    && !f.Contains("/bin/", StringComparison.Ordinal)),
        ];
    }

    [Fact(DisplayName = "no page, and nothing of the demo, uses the words tenant or workspace but the migration page")]
    public void Only_the_migration_page_uses_the_old_words()
    {
        var pages = Pages();
        var found = pages.Where(p => p != Migration && OldWords.IsMatch(Read(p)))
            .Select(p => p + ": " + OldWords.Match(Read(p)).Value).ToList();

        Assert.True(pages.Length >= 20, "only " + pages.Length + " files were scanned");
        Assert.Contains(Migration, pages);
        Assert.True(found.Count == 0, string.Join(Environment.NewLine, found));
        Assert.Matches(new Regex("tenant", RegexOptions.IgnoreCase), Read(Migration));
    }

    private static readonly string[] RemovedTypes =
    [
        "ITenantAccess", "RequireTenantOwnerAttribute", "RequireTenantMemberAttribute",
        "RequireTenantOwnerOrPermissionAttribute", "RequireScopeMutateAttribute", "McpTen" + "ancyAttribute",
        "McpTen" + "ancyClass", "McpPerm" + "ission", "McpPerm" + "issionAnswer", "RequestFacts",
        "PermissionDenialAudit", "IPermissionDenialAudit",
    ];

    private static readonly string[] RemovedMembers =
        ["SkipTenant" + "Resolution", "Admit" + "Tenancy", "Denial" + "Tenant"];

    private static readonly string[] RemovedProperties =
        ["ApiLiteTenantAccess", "ApiLiteRequestFacts", "ApiLiteTenantRouteToken", "ApiLiteScopeRouteToken"];

    [Fact(DisplayName = "the migration page names every removed type, member and build property, and none is shipped")]
    public void The_migration_page_lists_what_is_removed()
    {
        var page = Read(Migration);
        var runtime = typeof(McpHost).Assembly.GetTypes();
        var shipped = Read("src/Neemle.ApiLite/assets/Neemle.ApiLite.props")
            + Read("src/Neemle.ApiLite/assets/Neemle.ApiLite.targets");
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
            | BindingFlags.Static | BindingFlags.FlattenHierarchy;

        foreach (var name in RemovedTypes.Concat(RemovedMembers).Concat(RemovedProperties))
            Assert.Contains(name.Replace("Attribute", ""), page, StringComparison.Ordinal);
        Assert.Contains("McpHost.Audit", page, StringComparison.Ordinal);
        Assert.DoesNotContain("McpHost.Stamp", page, StringComparison.Ordinal);
        Assert.Contains("`Stamp` of your host class", page, StringComparison.Ordinal);
        Assert.Empty(typeof(McpHost).GetMember("Stamp", all));
        Assert.Contains("HasPermissionAsync(userId, permission, tenantId)", page, StringComparison.Ordinal);
        Assert.All(RemovedTypes, name => Assert.DoesNotContain(runtime, t => t.Name == name));
        Assert.All(RemovedMembers, name => Assert.Empty(runtime.SelectMany(t => t.GetMember(name, all))));
        Assert.All(RemovedProperties, name => Assert.DoesNotContain(name, shipped, StringComparison.Ordinal));
    }

    private sealed record Quoted(string File, string Code);

    private static List<Quoted> QuotedBlocks() =>
        [.. Regex.Matches(
                Read(Migration), @"<!-- quoted: (?<file>\S+) -->\r?\n```csharp\r?\n(?<code>.*?)\r?\n```",
                RegexOptions.Singleline)
            .Select(m => new Quoted(m.Groups["file"].Value, m.Groups["code"].Value))];

    private static string[] Lines(string text) =>
        [.. text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)];

    private static bool IsQuotedFrom(string code, string[] file)
    {
        var at = 0;
        foreach (var line in Lines(code))
        {
            at = Array.IndexOf(file, line, at);
            if (at < 0) return false;
            at++;
        }

        return true;
    }

    [Fact(DisplayName = "every block the migration page quotes is made of lines of the file it names, in the order "
        + "quoted")]
    public void Quoted_blocks_are_lines_of_their_files_in_order()
    {
        var blocks = QuotedBlocks();

        Assert.True(blocks.Count >= 8, "the page quotes " + blocks.Count + " blocks");
        foreach (var block in blocks)
            Assert.True(
                IsQuotedFrom(block.Code, Lines(Read(block.File))),
                block.File + " does not hold, in this order:\n" + block.Code);
        Assert.Contains(blocks, b => b.Code.Contains("ApiLiteModel(\"tenantId\"", StringComparison.Ordinal));
        Assert.Contains(blocks, b => b.Code.Contains("ApiLiteModel(\"orgId\"", StringComparison.Ordinal));
    }

    private const string SdkImplicitUsings = """
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Net.Http;
        global using System.Net.Http.Json;
        global using System.Threading;
        global using System.Threading.Tasks;
        global using Microsoft.AspNetCore.Builder;
        global using Microsoft.AspNetCore.Hosting;
        global using Microsoft.AspNetCore.Http;
        global using Microsoft.AspNetCore.Routing;
        global using Microsoft.Extensions.Configuration;
        global using Microsoft.Extensions.DependencyInjection;
        global using Microsoft.Extensions.Hosting;
        global using Microsoft.Extensions.Logging;

        """;

    private const string ActionFileUsings = "using Neemle.ApiLite;\nusing Microsoft.AspNetCore.Http;\n\n";

    private static SyntaxTree Implicit() => GeneratorCompileHarness.Parse(SdkImplicitUsings, null, "Implicit.g.cs");

    private static GeneratorCompileHarness.Outcome RunAsPrinted(
        IEnumerable<string> declarations, string members, string types)
    {
        var controller = ActionFileUsings
            + "[ApiController]\npublic sealed class C\n{\n    public C() { }\n" + members + "\n}\n";
        var trees = new List<SyntaxTree> { Implicit() };
        var number = 0;
        foreach (var block in declarations)
            trees.Add(GeneratorCompileHarness.Parse(block, null, "Declarations" + ++number + ".cs"));
        trees.Add(GeneratorCompileHarness.Parse(ModelRestHosts.Usings + types, null, "Types.cs"));
        trees.Add(GeneratorCompileHarness.Parse(controller, null, "Controller.cs"));
        var compilation = GeneratorCompileHarness.Compile(
            "Printed" + Guid.NewGuid().ToString("N"), trees, GeneratorCompileHarness.PlatformReferences());
        return GeneratorCompileHarness.Run(compilation, new ApiGenerator());
    }

    [Fact(DisplayName = "the page shows the usings the action blocks are compiled with")]
    public void The_action_blocks_name_their_usings()
    {
        var page = Read(Migration);

        Assert.Contains("`using Neemle.ApiLite;`", page, StringComparison.Ordinal);
        Assert.Contains("`using Microsoft.AspNetCore.Http;`", page, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the worked host shaped like a tenant builds, and its generator reports nothing")]
    public void The_first_worked_host_builds()
    {
        var blocks = QuotedBlocks();
        var declarations = blocks
            .Where(b => b.File.EndsWith("ModelRestHosts.cs", StringComparison.Ordinal)
                && b.Code.Contains("[assembly:", StringComparison.Ordinal)
                && !b.Code.Contains("orgId", StringComparison.Ordinal)
                && !b.Code.Contains("OrgFacts", StringComparison.Ordinal))
            .Select(b => b.Code).ToList();
        var members = blocks.Single(b => b.File.EndsWith("ModelEndpointGoldenTests.cs", StringComparison.Ordinal)).Code;

        var run = RunAsPrinted(declarations, members, ModelRestHosts.LeaseVibeTypes);

        Assert.Equal(3, declarations.Count);
        Assert.Contains(declarations, d => d.Contains("[assembly: ApiLiteModel(\"scopeId\"", StringComparison.Ordinal));
        Assert.Contains(declarations, d => d.Contains("ApiLiteDenialAudit", StringComparison.Ordinal));
        Assert.Empty(run.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(run.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(ModelRestRun.Ids(run));
        Assert.Contains("TenantPermission", run.Text("ApiLite.Endpoints.g.cs"), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the worked host with an organisation, a project and a job builds, and its generator reports "
        + "nothing")]
    public void The_second_worked_host_builds()
    {
        var blocks = QuotedBlocks();
        var declarations = blocks.Where(b => b.Code.Contains("[assembly:", StringComparison.Ordinal)
            && b.Code.Contains("Org", StringComparison.Ordinal)).Select(b => b.Code).ToList();
        var actions = blocks.Single(
            b => b.File.EndsWith("ModelSecondHostRuntimeTests.cs", StringComparison.Ordinal)).Code;
        var run = RunAsPrinted(declarations, actions, ModelRestHosts.SecondTypes);

        Assert.Empty(run.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(run.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(ModelRestRun.Ids(run));
        Assert.Contains("OrgPermission", run.Text("ApiLite.Endpoints.g.cs"), StringComparison.Ordinal);
        Assert.Contains("OrgOfProject", run.Text("ApiLite.Endpoints.g.cs"), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "each facts class the migration page quotes builds on its own, with the usings it shows")]
    public void The_facts_blocks_build_as_printed()
    {
        var facts = QuotedBlocks().Where(b => b.Code.Contains("class LvFacts", StringComparison.Ordinal)
            || b.Code.Contains("class OrgFacts", StringComparison.Ordinal)).ToList();

        Assert.Equal(2, facts.Count);
        foreach (var block in facts)
        {
            var compilation = GeneratorCompileHarness.Compile(
                "Facts" + Guid.NewGuid().ToString("N"),
                [Implicit(), GeneratorCompileHarness.Parse(block.Code, null, "Facts.cs")],
                GeneratorCompileHarness.PlatformReferences());
            Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        }
    }

    private const string ReadmePrelude = """
        public sealed record Item(Guid Id, string Name);

        public sealed class ItemStore
        {
            public Item? Find(Guid id) => null;
        }

        public static class ItemView
        {
            public static string Render(Item item) => item.Name;
        }

        """;

    private static List<string> ReadmeBlocks() =>
        [.. Regex.Matches(Read("README.md"), @"```csharp\r?\n(?<code>.*?)\r?\n```", RegexOptions.Singleline)
            .Select(m => m.Groups["code"].Value)];

    [Fact(DisplayName = "the README sample is the demo's form, with no access declaration, and it builds")]
    public void The_readme_sample_builds()
    {
        var blocks = ReadmeBlocks();
        var sample = blocks.Single(b => b.Contains("class ItemsController", StringComparison.Ordinal));
        var host = blocks.Single(b => b.Contains("[McpToolHost]", StringComparison.Ordinal));

        Assert.DoesNotContain("McpAccess", sample, StringComparison.Ordinal);
        var actionLines = Lines(sample).Where(l => !l.StartsWith("[ApiController(", StringComparison.Ordinal)
            && !l.StartsWith("public class", StringComparison.Ordinal) && l != "{" && l != "}").ToArray();
        Assert.True(
            IsQuotedFrom(string.Join("\n", actionLines), Lines(Read("demo/Items.cs"))),
            "the action of the README sample is not a run of lines of demo/Items.cs");

        var run = DemoBuild.Generate([("Prelude.cs", ReadmePrelude), ("Sample.cs", sample), ("Host.cs", host)]);

        Assert.Empty(run.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(run.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(ModelRestRun.Ids(run));
        Assert.Contains("items.get", run.Text("ApiLite.McpTools.g.cs"), StringComparison.Ordinal);
    }

    private static IEnumerable<string> CsharpBlocks(string page) =>
        Regex.Matches(Read(page), @"```csharp\r?\n(?<code>.*?)\r?\n```", RegexOptions.Singleline)
            .Select(m => m.Groups["code"].Value);

    [Fact(DisplayName = "a block that calls AddApiLite or MapApiLite, or names the McpToolHost, prints its using")]
    public void The_blocks_of_the_host_print_their_using()
    {
        var blocks = CsharpBlocks("README.md").Concat(CsharpBlocks("docs/installation-manual.md"))
            .Where(c => c.Contains("ApiLite(", StringComparison.Ordinal)
                || c.Contains("[McpToolHost]", StringComparison.Ordinal)
                || c.Contains("[ApiController", StringComparison.Ordinal))
            .ToList();

        Assert.Equal(4, blocks.Count);
        Assert.All(blocks, b => Assert.StartsWith("using Neemle.ApiLite;", b, StringComparison.Ordinal));
    }

    private static bool IsRunOf(string code, string[] file)
    {
        var lines = Lines(code);
        for (var at = 0; at + lines.Length <= file.Length; at++)
            if (file.AsSpan(at, lines.Length).SequenceEqual(lines)) return true;

        return false;
    }

    private static readonly Regex ApiParamHint = new(@"\[property: ApiParam\(""[^""]*""\)\] ");

    [Fact(DisplayName = "the four blocks of the dynamic fields page are runs of lines of demo/Items.cs, the first one "
        + "without the ApiParam hints")]
    public void The_dynamic_fields_blocks_are_lines_of_the_demo()
    {
        var blocks = CsharpBlocks("docs/dynamic-fields.md").ToList();
        var demo = Lines(Read("demo/Items.cs"));
        var abridged = Lines(ApiParamHint.Replace(Read("demo/Items.cs"), ""));

        Assert.Equal(4, blocks.Count);
        Assert.Contains("abridged", Read("docs/dynamic-fields.md"), StringComparison.Ordinal);
        Assert.True(IsRunOf(blocks[0], abridged), "the first block is not the demo's record without its hints");
        Assert.DoesNotContain("ApiParam", blocks[0], StringComparison.Ordinal);
        foreach (var block in blocks.Skip(1))
            Assert.True(IsRunOf(block, demo), "not a run of lines of demo/Items.cs:\n" + block);
    }

    [Fact(DisplayName = "the migration page and the configuration manual name the members the generated host "
        + "declares, and the codes")]
    public void The_migration_page_names_the_generated_host_members()
    {
        var page = Read(Migration);
        var generated = Read("src/Neemle.ApiLite.Generator/RegistrationGenerator.cs");

        string[] names =
        [
            "ApiLiteCatalogue", "ApiLiteOutputSchemas", "ApiLiteToolAccess", "ApiLiteRegister", "Catalogue",
            "OutputSchemas", "ToolAccess", "RequiresAuthentication", "Dispatch",
        ];
        foreach (var name in names)
        {
            Assert.Contains("\"" + name + "\"", generated, StringComparison.Ordinal);
            Assert.Contains("`" + name + "`", page, StringComparison.Ordinal);
            Assert.Contains("`" + name + "`", Read("docs/configuration-manual.md"), StringComparison.Ordinal);
        }

        foreach (var word in new[] { "`CS0102`", "`CS0114`", "Rename" })
            Assert.Contains(word, page, StringComparison.Ordinal);
    }

    private static string Flat(string page) => Regex.Replace(page, @"\s+", " ");

    private static string Row(string page, string first) =>
        page.Split('\n').Single(l => l.StartsWith("| `" + first + "` |", StringComparison.Ordinal));

    [Fact(DisplayName = "the pages say what the code does: the default of SkipResourceGates, the shape APILITE062 "
        + "reads, the models a denial audit takes and the write-audit need")]
    public void The_pages_say_what_the_code_does()
    {
        var manual = Flat(Read("docs/configuration-manual.md"));
        var concepts = Read("docs/concepts.md");
        var migration = Flat(Read(Migration));
        var diagnostics = Flat(Read("docs/diagnostics.md"));
        var registration = Row(concepts, "ApiLite.Registration.g.cs");
        var mcpRegistration = Row(concepts, "ApiLite.McpRegistration.g.cs");

        Assert.False(new ApiControllerAttribute().SkipResourceGates);
        Assert.Contains(
            "`SkipResourceGates` (default `false`, which runs the model gates; `true` makes the generator run no model "
            + "gate on that controller)",
            manual, StringComparison.Ordinal);
        Assert.DoesNotContain("default `false`, which makes the generator run no model gate", manual);

        Assert.Contains("`ValueTask<bool>`", migration, StringComparison.Ordinal);
        Assert.Contains("`ValueTask<bool>`", diagnostics, StringComparison.Ordinal);
        Assert.Contains("is not reported", migration, StringComparison.Ordinal);

        var audit = Row(concepts, "[AuditPermissionDenial(entityType, attempted)]");
        Assert.Contains("whose route names a declared model: when", audit, StringComparison.Ordinal);
        Assert.DoesNotContain("no parent", audit, StringComparison.Ordinal);

        Assert.DoesNotContain("ApiLiteWriteAudit", registration, StringComparison.Ordinal);
        Assert.Contains("ApiLiteWriteAudit", mcpRegistration, StringComparison.Ordinal);
        Assert.Contains("IAuthenticator", mcpRegistration, StringComparison.Ordinal);

        Assert.Contains("shows a caller only the tools it may call", Flat(concepts), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the pages say what the code does: the ids a tool reads, the defaults of the bindings, the "
        + "build properties and the members of the generated host")]
    public void The_pages_say_what_the_binding_code_does()
    {
        var manual = Flat(Read("docs/configuration-manual.md"));
        var migration = Flat(Read(Migration));
        var diagnostics = Flat(Read("docs/diagnostics.md"));
        var flatConcepts = Flat(Read("docs/concepts.md"));
        Assert.Contains("Its ids are still read", flatConcepts, StringComparison.Ordinal);
        Assert.DoesNotContain("no id is checked", flatConcepts, StringComparison.Ordinal);
        Assert.Contains("the other rows name types of the host, which have no default", flatConcepts);
        Assert.DoesNotContain("Every binding defaults to a type the runtime ships", flatConcepts);
        Assert.Contains("in the order of the tool's `[McpAccess]` attributes", flatConcepts, StringComparison.Ordinal);

        Assert.DoesNotContain("The suffix of the message names the assembly", diagnostics, StringComparison.Ordinal);
        Assert.Null(typeof(McpHost).Assembly.GetType("Neemle.ApiLite.ResolvableKinds"));
        Assert.Contains("except `ApiLiteResolvableKinds`", manual, StringComparison.Ordinal);
        Assert.Contains("except `ApiLiteResolvableKinds`", Flat(Read("docs/build-properties.md")));
        Assert.Contains("are refused on its REST actions", manual, StringComparison.Ordinal);
        Assert.Contains("`ApiLiteRegister(int)` or `Dispatch(int)`, builds", migration, StringComparison.Ordinal);
        Assert.Contains("`CS0111`", migration, StringComparison.Ordinal);
        Assert.Contains("does not override a `Dispatch` of `McpHost`", migration, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the pages state the authenticator facade, the Resolved access, the guards of APILITE064 and "
        + "the host with no model as the code has them")]
    public void The_pages_do_not_overstate_what_the_code_does()
    {
        var readme = Flat(Read("README.md"));
        var concepts = Flat(Read("docs/concepts.md"));
        var manual = Flat(Read("docs/configuration-manual.md"));
        var migration = Flat(Read(Migration));
        var diagnostics = Flat(Read("docs/diagnostics.md"));

        Assert.NotNull(typeof(McpHost).Assembly.GetType("Neemle.ApiLite.ProviderChainAuthenticator"));
        Assert.Single(typeof(IAuthorizer).GetMethods());
        Assert.Contains("internal facade over the providers configured with `options.Auth`", readme);
        Assert.DoesNotContain("It ships no `IAuthenticator` and no `IAuthorizer`", readme);
        Assert.Contains("registers an internal `IAuthenticator` only when the host registered none", concepts);
        Assert.Contains("registers an internal `IAuthenticator` only when the host registered none", manual);

        Assert.Contains("for a method served only as a tool, which this project declares, it names none", diagnostics);
        Assert.DoesNotContain("and that is not virtual", diagnostics);
        Assert.Contains("a `Resolved` access always calls `Resolve`", concepts);
        Assert.DoesNotContain("whose optional model arguments are all absent", concepts);
        Assert.Contains("for `APILITE064` only", migration);
        Assert.DoesNotContain("or sets `SkipResourceGates`, or marks the tool `Unscoped`", migration);
        Assert.Contains("every `Resolve` runs first, then every id is read", migration);

        Assert.DoesNotContain("A host that declares no model writes none", manual);
        Assert.DoesNotContain("writes no access declaration on any tool", migration);
        Assert.Contains("a `Bound` or `Resolved` one names a model nobody declares: `APILITE026`", migration);
        Assert.DoesNotContain("chapter 1", Read("docs/dynamic-fields.md"));
    }

    private static readonly string[] DeclarationIds =
    [
        "APILITE002", "APILITE004", "APILITE018", "APILITE019", "APILITE020", "APILITE021", "APILITE022", "APILITE023",
        "APILITE024", "APILITE025", "APILITE026", "APILITE027", "APILITE028", "APILITE034", "APILITE035", "APILITE040",
        "APILITE054", "APILITE055", "APILITE056", "APILITE057", "APILITE058", "APILITE059", "APILITE060", "APILITE061",
        "APILITE062", "APILITE063", "APILITE064", "APILITE065",
    ];

    private static Dictionary<string, DiagnosticDescriptor> Descriptors() =>
        typeof(ApiGenerator).Assembly.GetTypes()
            .SelectMany(t => t.GetFields(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(f => f.FieldType == typeof(DiagnosticDescriptor))
            .Select(f => (DiagnosticDescriptor)f.GetValue(null)!)
            .GroupBy(d => d.Id).ToDictionary(g => g.Key, g => g.First());

    [Fact(DisplayName = "the diagnostics page has one neutral row for each id of the model declarations, equal to the "
        + "release row and to the descriptor's severity and category")]
    public void The_diagnostics_page_has_a_row_for_every_declaration_id()
    {
        var page = Read("docs/diagnostics.md").Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        var release = Read("src/Neemle.ApiLite.Generator/AnalyzerReleases.Unshipped.md")
            .Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        var descriptors = Descriptors();
        var problems = new List<string>();

        foreach (var id in DeclarationIds)
        {
            var rows = page.Where(l => l.StartsWith($"| `{id}` |", StringComparison.Ordinal)).ToArray();
            var released = release.Where(l => l.StartsWith(id + " | ", StringComparison.Ordinal)).ToArray();
            if (rows.Length != 1 || released.Length != 1 || !descriptors.TryGetValue(id, out var descriptor))
            {
                problems.Add($"{id}: {rows.Length} page rows, {released.Length} release rows, "
                    + $"descriptor {(descriptors.ContainsKey(id) ? "found" : "missing")}");
                continue;
            }

            var cells = rows[0].Trim('|').Split('|', 3).Select(c => c.Trim()).ToArray();
            var notes = released[0].Split('|', 4).Select(c => c.Trim()).ToArray();
            if (cells[2] != notes[3]) problems.Add($"{id}: the page text differs from the release row");
            if (cells[1] != notes[2] || cells[1] != descriptor.DefaultSeverity.ToString())
                problems.Add($"{id}: severity {cells[1]}, release {notes[2]}, descriptor {descriptor.DefaultSeverity}");
            if (notes[1] != descriptor.Category) problems.Add($"{id}: category {notes[1]} of {descriptor.Category}");
            foreach (var text in new[] { rows[0], descriptor.Title.ToString(), descriptor.MessageFormat.ToString() })
                if (OldWords.IsMatch(text)) problems.Add($"{id}: names {OldWords.Match(text).Value}: {text}");
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact(DisplayName = "the denial-audit row of a tool names the missing declaration and its remedy, on the page "
        + "and in the release file alike")]
    public void The_034_row_names_the_denial_audit_declaration()
    {
        var page = Read("docs/diagnostics.md").Split('\n').Single(l => l.StartsWith("| `APILITE034` |"));
        var release = Read("src/Neemle.ApiLite.Generator/AnalyzerReleases.Unshipped.md")
            .Split('\n').Single(l => l.StartsWith("APILITE034 |"));

        foreach (var row in new[] { page, release })
        {
            Assert.Contains("[assembly: ApiLiteDenialAudit] service", row, StringComparison.Ordinal);
            Assert.Contains("chain ends at a Guid id", row, StringComparison.Ordinal);
        }
    }

    private static readonly Regex PathSpan = new(
        @"^(?<path>(?:src|tests|docs|demo|scripts|docker)/[A-Za-z0-9_./-]+?)(?::\d+(?:-\d+)?)?$",
        RegexOptions.Compiled);

    [Fact(DisplayName = "every repository path a page names in code font exists")]
    public void Named_paths_exist()
    {
        var pages = Pages().Where(p => p.EndsWith(".md", StringComparison.Ordinal)).ToArray();
        var missing = new List<string>();
        var checkedPaths = 0;
        foreach (var page in pages)
        {
            var text = Regex.Replace(Read(page), @"<!--.*?-->", "", RegexOptions.Singleline);
            foreach (Match span in Regex.Matches(text, @"`([^`\n]+)`"))
            {
                var match = PathSpan.Match(span.Groups[1].Value);
                if (!match.Success) continue;
                var path = match.Groups["path"].Value;
                if (path.Contains("...", StringComparison.Ordinal) || path.Contains("/bin/", StringComparison.Ordinal)
                    || path.Contains("/obj/", StringComparison.Ordinal)) continue;
                checkedPaths++;
                var full = Path.Combine(LibraryTree.Root, path);
                if (!File.Exists(full) && !Directory.Exists(full)) missing.Add(page + ": " + path);
            }
        }

        Assert.True(checkedPaths >= 25, "only " + checkedPaths + " paths were found");
        Assert.True(missing.Count == 0, string.Join(Environment.NewLine, missing.Distinct()));
    }
}
