using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-241 AC5: a protocol's runtime can be trimmed because nothing outside its folder names a type of it. The sources
// are read, not the assembly, so that a use inside a method body is seen too. The folders are the surfaces after REST
// and MCP; Protocols/ is the common layer of all of them and is not one.
[Trait("Layer", "Unit")]
public sealed partial class ProtocolBoundaryTests
{
    private static readonly string Runtime =
        Path.Combine(LibraryTree.Root, "src", "Neemle.ApiLite.Runtime");

    private static readonly string[] Folders =
        [.. Enum.GetNames<AuthSurface>().Except([nameof(AuthSurface.Rest), nameof(AuthSurface.Mcp)])];

    [GeneratedRegex(@"//[^\n]*|/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comments();

    [GeneratedRegex(@"\b(?:class|struct|interface|enum|record)\s+(?:class\s+|struct\s+)?([A-Z]\w*)")]
    private static partial Regex Declarations();

    // The runtime's sources as (path under the runtime with '/', text without comments).
    private static (string Path, string Text)[] Sources() =>
    [
        .. LibraryTree.SourceFiles(Runtime).Select(file => (
            Path.GetRelativePath(Runtime, file).Replace('\\', '/'),
            Comments().Replace(File.ReadAllText(file), ""))),
    ];

    private static bool InAProtocolFolder(string path) =>
        Folders.Any(folder => path.StartsWith(folder + "/", StringComparison.Ordinal));

    private static string[] ProtocolTypes((string Path, string Text)[] sources) =>
    [
        .. sources.Where(source => InAProtocolFolder(source.Path))
            .SelectMany(source => Declarations().Matches(source.Text).Select(match => match.Groups[1].Value))
            .Distinct().Order(StringComparer.Ordinal),
    ];

    // Every line outside the protocols' folders that names a type of one.
    private static string[] Uses((string Path, string Text)[] sources, string[] types) =>
    [
        .. sources.Where(source => !InAProtocolFolder(source.Path))
            .SelectMany(source => source.Text.Split('\n').Select(line => (source.Path, Line: line.Trim())))
            .Where(at => types.Any(type => Regex.IsMatch(at.Line, $@"\b{type}\b")))
            .Select(at => at.Path + ": " + at.Line)
            .Order(StringComparer.Ordinal),
    ];

    [Fact(DisplayName = "[APIL-241 AC5] the only uses of a protocol's type outside its folder are the two option "
        + "properties of ApiLiteOptions, so MapApiLite names none")]
    public void Nothing_outside_a_protocol_folder_names_its_types()
    {
        var sources = Sources();
        var types = ProtocolTypes(sources);

        Assert.Contains("GrpcOptions", types);
        Assert.Contains("SoapOptions", types);
        Assert.Contains(sources, source => source.Path == "ApiLiteExtensions.cs");
        Assert.Equal(
            [
                "ApiLiteOptions.cs: public GrpcOptions Grpc { get; } = new();",
                "ApiLiteOptions.cs: public SoapOptions Soap { get; } = new();",
            ],
            Uses(sources, types));
    }

    [Fact(DisplayName = "[APIL-241 AC5] the scan sees a planted use, and passes a comment and a surface's name")]
    public void The_scan_sees_a_planted_use()
    {
        (string, string)[] planted =
        [
            ("Grpc/GrpcEndpoint.cs", "internal static class GrpcEndpoint;\nrecord struct GrpcFrame(int A);"),
            ("ApiLiteExtensions.cs", "        GrpcEndpoint.Map(app);\n        var surface = AuthSurface.Grpc;"),
            ("Protocols/Common.cs", Comments().Replace("// GrpcFrame is read elsewhere\nGrpcFrame frame;", "")),
        ];

        var types = ProtocolTypes(planted);

        Assert.Equal(["GrpcEndpoint", "GrpcFrame"], types);
        Assert.Equal(
            ["ApiLiteExtensions.cs: GrpcEndpoint.Map(app);", "Protocols/Common.cs: GrpcFrame frame;"],
            Uses(planted, types));
    }
}
