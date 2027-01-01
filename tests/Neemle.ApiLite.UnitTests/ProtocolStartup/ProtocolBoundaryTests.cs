using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-241 AC5: a protocol's runtime can be trimmed because nothing outside its folder names a type of it, another
// protocol included. The sources are parsed, not the assembly, so that a use inside a method body is seen too. The
// folders are the surfaces after REST and MCP; Protocols/ is the common layer of all of them and is not one.
[Trait("Layer", "Unit")]
public sealed class ProtocolBoundaryTests
{
    private static readonly string Runtime =
        Path.Combine(LibraryTree.Root, "src", "Neemle.ApiLite.Runtime");

    private static readonly string[] Folders =
        [.. Enum.GetNames<AuthSurface>().Except([nameof(AuthSurface.Rest), nameof(AuthSurface.Mcp)])];

    // The runtime's sources as (path under the runtime with '/', syntax tree). Comments and string contents are no
    // identifiers of a tree, so neither counts as a use and neither hides one.
    private static (string Path, SyntaxTree Tree)[] Sources() =>
    [
        .. LibraryTree.SourceFiles(Runtime).Select(file => Source(
            Path.GetRelativePath(Runtime, file).Replace('\\', '/'), File.ReadAllText(file))),
    ];

    private static (string Path, SyntaxTree Tree) Source(string path, string text) =>
        (path, CSharpSyntaxTree.ParseText(text));

    private static bool In(string folder, string path) => path.StartsWith(folder + "/", StringComparison.Ordinal);

    // The name a use of a declaration is written with: a type's, and an extension method's, which is called without
    // its class being named.
    private static string? NameOf(SyntaxNode node) => node switch
    {
        BaseTypeDeclarationSyntax type => type.Identifier.ValueText,
        DelegateDeclarationSyntax type => type.Identifier.ValueText,
        MethodDeclarationSyntax method when Extends(method) => method.Identifier.ValueText,
        _ => null,
    };

    private static bool Extends(MethodDeclarationSyntax method) =>
        method.ParameterList.Parameters.Any(parameter => parameter.Modifiers.Any(SyntaxKind.ThisKeyword));

    private static string[] NamesOf((string Path, SyntaxTree Tree)[] sources, string folder) =>
    [
        .. sources.Where(source => In(folder, source.Path))
            .SelectMany(source => source.Tree.GetRoot().DescendantNodes())
            .Select(NameOf).OfType<string>().Distinct().Order(StringComparer.Ordinal),
    ];

    // Every line outside one protocol's folder that names a type or an extension method of it.
    private static IEnumerable<string> UsesOf((string Path, SyntaxTree Tree)[] sources, string folder)
    {
        var names = NamesOf(sources, folder);
        foreach (var (path, tree) in sources.Where(source => !In(folder, source.Path)))
        {
            var lines = tree.GetText().Lines;
            foreach (var token in tree.GetRoot().DescendantTokens())
            {
                if (!token.IsKind(SyntaxKind.IdentifierToken) || !names.Contains(token.ValueText)) continue;
                var line = token.GetLocation().GetLineSpan().StartLinePosition.Line;
                yield return path + ": " + lines[line].ToString().Trim();
            }
        }
    }

    private static string[] Uses((string Path, SyntaxTree Tree)[] sources) =>
        [.. Folders.SelectMany(folder => UsesOf(sources, folder)).Distinct().Order(StringComparer.Ordinal)];

    [Fact(DisplayName = "[APIL-241 AC5] the only uses of a protocol's type outside its folder are the two option "
        + "properties of ApiLiteOptions, so MapApiLite names none")]
    public void Nothing_outside_a_protocol_folder_names_its_types()
    {
        var sources = Sources();

        Assert.Contains("GrpcOptions", NamesOf(sources, "Grpc"));
        Assert.Contains("SoapOptions", NamesOf(sources, "Soap"));
        Assert.Contains(sources, source => source.Path == "ApiLiteExtensions.cs");
        Assert.Equal(
            [
                "ApiLiteOptions.cs: public GrpcOptions Grpc { get; } = new();",
                "ApiLiteOptions.cs: public SoapOptions Soap { get; } = new();",
            ],
            Uses(sources));
    }

    [Fact(DisplayName = "[APIL-241 AC5] the scan sees a use in a body, after a URL in a string, in another "
        + "protocol's folder and of an extension method, and passes a comment and a surface's name")]
    public void The_scan_sees_a_planted_use()
    {
        (string Path, SyntaxTree Tree)[] planted =
        [
            Source("Grpc/GrpcEndpoint.cs", "static class GrpcEndpoint;\ndelegate void GrpcFrame(int a);"),
            Source("Soap/SoapEndpoint.cs", "class SoapEndpoint\n{\n    void Map() => GrpcEndpoint.Map();\n}"),
            Source("Grpc/GrpcRoutes.cs", "static class GrpcRoutes\n{\n    static void MapWire(this object app) { }\n}"),
            Source(
                "ApiLiteExtensions.cs",
                "class C\n{\n    // GrpcFrame in a comment\n"
                + "    void M() { var u = \"https://x\"; GrpcEndpoint.Map(); }\n"
                + "    AuthSurface surface = AuthSurface.Grpc;\n    GrpcFrame frame;\n"
                + "    void W(object app) => app.MapWire();\n}"),
        ];

        Assert.Equal(
            [
                "ApiLiteExtensions.cs: GrpcFrame frame;",
                "ApiLiteExtensions.cs: void M() { var u = \"https://x\"; GrpcEndpoint.Map(); }",
                "ApiLiteExtensions.cs: void W(object app) => app.MapWire();",
                "Soap/SoapEndpoint.cs: void Map() => GrpcEndpoint.Map();",
            ],
            Uses(planted));
    }
}
