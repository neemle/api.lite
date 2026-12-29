using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationBoundaryTests
{
    private static readonly HashSet<string> Watched =
    [
        "GetAttribute", "PostAttribute", "PutAttribute", "DeleteAttribute",
        "AuthorizeAttribute", "RequirePermissionAttribute", "PermissionAttribute", "AuditPermissionDenialAttribute",
        "DenialAuditAttribute", "CurrentUserAttribute", "CurrentPatAttribute", "McpAccessAttribute",
        "AccessAttribute",
    ];

    private static readonly (string File, string Names, string Reason)[] Allowed =
    [
        ("OperationReader.cs", "DeleteAttribute GetAttribute PostAttribute PutAttribute",
            "the one place a verb attribute names a verb"),
        ("ActionSecurity.cs",
            "AuditPermissionDenialAttribute AuthorizeAttribute CurrentUserAttribute DenialAuditAttribute "
            + "PermissionAttribute RequirePermissionAttribute",
            "the one reader of an action's security, and the one rule of whether it needs a caller"),
        ("ParameterRoles.cs", "CurrentPatAttribute CurrentUserAttribute",
            "the one classification of a parameter's role, which OperationReader asks"),
        ("EndpointEmit.cs", "AuthorizeAttribute",
            "writes the attribute onto the mapped route as endpoint metadata; it reads none"),
        ("BodyGraph.cs", "CurrentPatAttribute CurrentUserAttribute",
            "the body graph of [McpTool] methods skips supplied parameters; a tool need not be a REST action"),
        ("BoundTypes.cs", "CurrentPatAttribute CurrentUserAttribute",
            "tells which parameters of a method are supplied, so their types are not bound"),
        ("ToolArguments.cs", "CurrentPatAttribute CurrentUserAttribute",
            "a supplied parameter is no argument a tool caller sends"),
        ("McpToolGenerator.cs", "CurrentPatAttribute CurrentUserAttribute",
            "binds the parameters of a tool wrapper; REST and MCP are not moved onto one call"),
        ("McpToolGenerator.Security.cs", "CurrentPatAttribute",
            "refuses a tool whose token parameter cannot hold an absent token"),
        ("McpToolGenerator.Access.cs", "AccessAttribute McpAccessAttribute",
            "reads [McpAccess], which only a tool has"),
        ("UnaskedGate.Remedies.cs", "AuthorizeAttribute",
            "names [Authorize] in the remedy of a diagnostic; it reads no attribute by it"),
        ("UndeclaredLibraryModel.Tool.cs", "AccessAttribute",
            "reads a tool's [McpAccess] to word the remedy of a diagnostic"),
        ("UnaskedGate.Judge.cs",
            "AccessAttribute AuthorizeAttribute CurrentPatAttribute CurrentUserAttribute PermissionAttribute",
            "reports declarations no surface asks, so it has to recognise each of them wherever it stands"),
        ("Events/McpEventDeclarations.cs", "AuthorizeAttribute PermissionAttribute",
            "reads who may see an MCP event type, which is a type and no action"),
    ];

    [Fact(DisplayName = "[APIL-217] no generator source but the listed ones names a verb or security attribute, and "
        + "each listed one names exactly what its reason covers")]
    public void Attribute_names_stay_where_they_are_listed()
    {
        var root = Path.Combine(LibraryTree.Root, "src", "Neemle.ApiLite.Generator");
        var found = Sources(root)
            .Select(file => (File: Path.GetRelativePath(root, file).Replace('\\', '/'),
                Names: Named(File.ReadAllText(file))))
            .Where(x => x.Names.Length > 0)
            .Select(x => x.File + ": " + x.Names)
            .Order(StringComparer.Ordinal);

        Assert.Equal(Allowed.Select(a => a.File + ": " + a.Names).Order(StringComparer.Ordinal), found);
        Assert.All(Allowed, a => Assert.False(string.IsNullOrWhiteSpace(a.Reason)));
    }

    [Theory(DisplayName = "[APIL-217] the REST and OpenAPI generators take verbs and security from the one reader")]
    [InlineData("ApiGenerator.cs")]
    [InlineData("OpenApiGenerator.cs")]
    public void The_generators_read_through_the_reader(string file)
    {
        var code = File.ReadAllText(LibraryTree.Path("src", "Neemle.ApiLite.Generator", file));

        Assert.Contains("OperationReader.Read(s, declarations)", code, StringComparison.Ordinal);
        Assert.DoesNotContain("ActionSecurity.Of(", code, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-217] an attribute is named by its identifier, its metadata name, its source spelling "
        + "without the suffix, the bracketed form a generator would write, or an attribute of the source itself")]
    [InlineData("class P { string A = ActionSecurity.AuthorizeAttribute; }", "AuthorizeAttribute")]
    [InlineData("class P { string A = \"Neemle.ApiLite.AuthorizeAttribute\"; }", "AuthorizeAttribute")]
    [InlineData("class P { string A = \"\"\"Neemle.ApiLite.AuthorizeAttribute\"\"\"; }", "AuthorizeAttribute")]
    [InlineData("class P { string A = \"global::Neemle.ApiLite.Authorize\"; }", "AuthorizeAttribute")]
    [InlineData("class P { string A = \"Neemle.ApiLite.CurrentUser\"; }", "CurrentUserAttribute")]
    [InlineData("class P { string A = \"[RequirePermission]\"; }", "RequirePermissionAttribute")]
    [InlineData("class P { [Authorize] void A() { } }", "AuthorizeAttribute")]
    [InlineData("class P { [Neemle.ApiLite.CurrentPat] void A() { } }", "CurrentPatAttribute")]
    [InlineData("class P { string A(int x) => $\"Neemle.ApiLite.GetAttribute{x}\"; }", "GetAttribute")]
    [InlineData("class P { bool A(bool Authorize) => Authorize; string B = \"Get\"; }", "")]
    [InlineData("class P { string A = \"add [Authorize] to the action\"; }", "")]
    public void Every_spelling_of_an_attribute_is_seen(string code, string names) =>
        Assert.Equal(names, Named(code));

    private static IEnumerable<string> Sources(string root) =>
        Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(file => !Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar)
                .Any(part => part is "bin" or "obj"));

    private static string Named(string code)
    {
        var root = CSharpSyntaxTree.ParseText(code).GetRoot();
        var written = root.DescendantNodes().OfType<AttributeSyntax>()
            .Select(a => Full(a.Name.ToString().Split('.', ':')[^1]));
        return string.Join(" ", root.DescendantTokens().Select(Watch).Concat(written)
            .OfType<string>()
            .Distinct()
            .Order(StringComparer.Ordinal));
    }

    private static string? Full(string name)
    {
        var full = name.EndsWith("Attribute", StringComparison.Ordinal) ? name : name + "Attribute";
        return Watched.Contains(full) ? full : null;
    }

    private static string? Watch(SyntaxToken token)
    {
        if (token.IsKind(SyntaxKind.IdentifierToken))
            return Watched.Contains(token.ValueText) ? token.ValueText : null;
        return token.Kind() is SyntaxKind.StringLiteralToken or SyntaxKind.InterpolatedStringTextToken
            or SyntaxKind.SingleLineRawStringLiteralToken or SyntaxKind.MultiLineRawStringLiteralToken
            ? Spelt(token.ValueText)
            : null;
    }

    private static string? Spelt(string text)
    {
        var last = text[(text.LastIndexOf('.') + 1)..];
        if (Watched.Contains(last)) return last;

        var written = Regex.Match(
            text, @"^(?:\[(?<name>\w+)\]|(?:global::)?Neemle\.ApiLite\.(?:\w+\.)*(?<name>\w+))$");
        return written.Success ? Full(written.Groups["name"].Value) : null;
    }
}
