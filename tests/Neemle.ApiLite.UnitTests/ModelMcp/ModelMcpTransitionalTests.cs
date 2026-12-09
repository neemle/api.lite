using System.Reflection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ModelMcpTransitionalTests
{
    private static readonly System.Text.RegularExpressions.Regex Words =
        new(@"tenant|workspace|\bscope", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static readonly string[] Accessors =
    [
        "TenantOwner", "TenantMember", "OwnerOrPermission", "ScopeMutate", "TenantRole", "TenantPredicates",
        "DefaultAccess", "AsksTenant", "AsksScope",
    ];

    private static readonly Microsoft.CodeAnalysis.DiagnosticDescriptor[] Descriptors =
    [
        McpToolGenerator.ScopeUnclassified, McpToolGenerator.ScopeKindNotCovered,
        McpToolGenerator.ScopeIdArgUndeclared, McpToolGenerator.TenancyTenantFreeNoReason,
        McpToolGenerator.ScopeShape, McpToolGenerator.ScopeArgUndeclared, McpToolGenerator.ScopeNotCarried,
        McpToolGenerator.InvalidMcpDenialAudit, McpToolGenerator.InvalidMcpRoleGate,
    ];

    [Fact(DisplayName = "the transitional accessors of the shared reader are gone: no file, no member")]
    public void The_transitional_accessors_are_gone()
    {
        var generator = Path.Combine(LibraryTree.Root, "src", "Neemle.ApiLite.Generator");
        Assert.True(File.Exists(Path.Combine(generator, "ActionSecurity.cs")));
        Assert.False(File.Exists(Path.Combine(generator, "ActionSecurity.Transitional.cs")));
        var members = typeof(ActionSecurity.Security)
            .GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
            .Select(m => m.Name).ToHashSet(StringComparer.Ordinal);

        Assert.All(Accessors, name => Assert.DoesNotContain(name, members));
        Assert.DoesNotContain(
            Directory.EnumerateFiles(generator, "*.cs", SearchOption.AllDirectories),
            file => File.ReadAllText(file).Contains("ActionSecurity.Transitional", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "the title and the text of the MCP access descriptors name no tenant, workspace or scope")]
    public void The_descriptors_are_neutral()
    {
        foreach (var descriptor in Descriptors)
        {
            var text = descriptor.Title + " " + descriptor.MessageFormat;
            Assert.DoesNotMatch(Words, text);
        }
    }

    [Fact(DisplayName = "the release rows of the MCP access ids keep their ids, one row each, in the neutral words")]
    public void The_release_rows_are_neutral()
    {
        var ids = new[]
        {
            "APILITE022", "APILITE023", "APILITE024", "APILITE025", "APILITE026", "APILITE027", "APILITE028",
            "APILITE034", "APILITE035",
        };
        var rows = File
            .ReadAllLines(LibraryTree.Path("src", "Neemle.ApiLite.Generator", "AnalyzerReleases.Unshipped.md"))
            .Where(l => ids.Any(i => l.StartsWith(i + " | ApiLite | Error | ", StringComparison.Ordinal))).ToList();

        Assert.Equal(ids.Length, rows.Count);
        Assert.Equal(
            ids.Order(StringComparer.Ordinal), Descriptors.Select(d => d.Id).Order(StringComparer.Ordinal));
        Assert.All(rows, r => Assert.DoesNotMatch(Words, r));
    }

    [Fact(DisplayName = "the access declaration holds exactly what it is given, and nothing by default")]
    public void The_declaration_holds_what_it_is_given()
    {
        var empty = new McpAccessAttribute(McpAccessClass.Bound);
        var given = new McpAccessAttribute(McpAccessClass.Resolved)
        {
            Model = "m", Arg = "a", Kind = "k", IdArg = "i", Reason = "r", AbsentReason = "s",
        };

        Assert.Equal(["Bound", "", "", "", "", "", ""],
            [
                empty.Access.ToString(), empty.Model, empty.Arg, empty.Kind, empty.IdArg, empty.Reason,
                empty.AbsentReason,
            ]);
        Assert.Equal(["Resolved", "m", "a", "k", "i", "r", "s"],
            [
                given.Access.ToString(), given.Model, given.Arg, given.Kind, given.IdArg, given.Reason,
                given.AbsentReason,
            ]);
    }

    [Fact(DisplayName = "the access declaration is an inert attribute with the three classes")]
    public void The_declaration_is_inert_metadata()
    {
        Assert.Equal(["Bound", "Resolved", "Unscoped"], Enum.GetNames<McpAccessClass>());
        var usage = typeof(McpAccessAttribute).GetCustomAttribute<AttributeUsageAttribute>()!;
        Assert.Equal(AttributeTargets.Method, usage.ValidOn);
        Assert.True(usage.AllowMultiple);
        Assert.DoesNotContain(
            typeof(McpAccessAttribute).GetMethods(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly),
            m => !m.IsSpecialName);
    }
}
