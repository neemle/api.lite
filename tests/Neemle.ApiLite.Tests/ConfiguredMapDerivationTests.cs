using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class ConfiguredMapDerivationTests
{
    private const string MarkerPath = "src/Neemle.ApiLite.Runtime/McpConfiguredMapAttribute.cs";
    private const string ReaderPath = "src/Neemle.ApiLite.Generator/ConfiguredMapContainer.cs";
    private const string OpenApiWalk = "src/Neemle.ApiLite.Generator/OpenApiGenerator.cs";
    private const string OutputSchemaWalk = "src/Neemle.ApiLite.Generator/McpEnvelopeSchema.cs";
    private const string ToolWalk = "src/Neemle.ApiLite.Generator/McpToolGenerator.cs";
    private const string RestBodyWalk = "src/Neemle.ApiLite.Generator/ApiGenerator.cs";
    private const string Elsewhere = "src/Neemle.ApiLite.Runtime/Planted.cs";

    private const string MarkerDeclaration = "class McpConfiguredMapAttribute";
    private const string MarkerMetadataNameInner = "Neemle.ApiLite.McpConfiguredMapAttribute";
    private const string MarkerMetadataName = "\"" + MarkerMetadataNameInner + "\"";
    private const string Reader = "ConfiguredMapContainer";
    private const string ReaderCall = Reader + ".";
    private const string ReaderSuffix = "Container";
    private const string ContainerName = "\"fields\"";
    private const string ValueDeclaration =
        "\\\"additionalProperties\\\":{\\\"type\\\":[\\\"string\\\",\\\"number\\\",\\\"boolean\\\",\\\"null\\\"]}";

    private static readonly (string Walk, int Calls)[] Walks = [(OpenApiWalk, 7), (OutputSchemaWalk, 6), (ToolWalk, 6), (RestBodyWalk, 1)];

    private static readonly string[] Pinned = [MarkerPath, ReaderPath, OpenApiWalk, OutputSchemaWalk, ToolWalk, RestBodyWalk];

    private static readonly string[] MarkerSpellings =
        [MarkerMetadataNameInner, "McpConfiguredMapAttribute", "McpConfiguredMap", "Neemle.ApiLite.McpConfiguredMap"];

    private static readonly string[] Unforgeable =
        ["private const string MarkerAttribute =", "private Verdict(", "Node(Verdict ", "Alone(Verdict ", "Declarable(Verdict "];

    private static readonly Regex Concept = new("ConfiguredMap", RegexOptions.IgnoreCase);

    private static readonly HashSet<SyntaxKind> LiteralKinds =
    [
        SyntaxKind.StringLiteralToken, SyntaxKind.Utf8StringLiteralToken, SyntaxKind.CharacterLiteralToken,
        SyntaxKind.SingleLineRawStringLiteralToken, SyntaxKind.MultiLineRawStringLiteralToken,
        SyntaxKind.Utf8SingleLineRawStringLiteralToken, SyntaxKind.Utf8MultiLineRawStringLiteralToken,
        SyntaxKind.InterpolatedStringTextToken,
    ];

    private static readonly HashSet<SyntaxKind> LiteralFenceKinds =
    [
        SyntaxKind.InterpolatedStringStartToken, SyntaxKind.InterpolatedVerbatimStringStartToken,
        SyntaxKind.InterpolatedSingleLineRawStringStartToken, SyntaxKind.InterpolatedMultiLineRawStringStartToken,
        SyntaxKind.InterpolatedStringEndToken, SyntaxKind.InterpolatedRawStringEndToken,
    ];

    [Fact(DisplayName = "the scope-shaped decision is made at one point: one marker, one reader, every walk through it")]
    public void The_library_tree_derives_the_scope_shaped_container_at_one_point()
    {
        var corpus = LibraryCorpus();

        Assert.All(Pinned, p => Assert.True(corpus.ContainsKey(p), "pinned file absent from the corpus: " + p));
        var findings = Findings(corpus);
        Assert.True(findings.Count == 0, "findings:\n" + string.Join("\n", findings));
    }

    public static TheoryData<string, string, string, string> Plants() => new()
    {
        { "C0", OpenApiWalk, "", "" },
        { "C1", Elsewhere, "", "public sealed class McpConfiguredMapAttribute : System.Attribute;" },
        { "C2", Elsewhere, "", "static class P { const string M = " + MarkerMetadataName + "; }" },
        { "C3", ToolWalk, "", "static class P { static string R => ConfiguredMapContainer.ScalarValues; }" },
        { "C3", ToolWalk, "", "static class P { static bool configuredMapShaped; }" },
        { "C3", ToolWalk, "", "static class P { const string M = \"McpConfiguredMap\"; }" },
        { "C3", ToolWalk, "", "static class P { const string F = \"Fields\"; }" },
        { "C5", Elsewhere, "", "static class P { const string V = \"" + ValueDeclaration + "\"; }" },
        { "C6", ReaderPath, "private Verdict(", "internal Verdict(" },
    };

    [Theory(DisplayName = "each clause of the one-point derivation reports the violation planted for it, and only that one")]
    [MemberData(nameof(Plants))]
    public void Each_clause_reports_its_planted_violation(string clause, string file, string find, string replace)
    {
        var corpus = new Dictionary<string, string>(LibraryCorpus(), StringComparer.Ordinal);
        Assert.Empty(Findings(corpus));

        if (clause == "C0") corpus.Remove(file);
        else if (find.Length == 0) corpus[file] = (corpus.TryGetValue(file, out var text) ? text + "\n" : "") + replace + "\n";
        else
        {
            var planted = corpus[file].Replace(find, replace, StringComparison.Ordinal);
            Assert.NotEqual(corpus[file], planted);
            corpus[file] = planted;
        }

        var finding = Assert.Single(Findings(corpus));
        Assert.StartsWith(clause + " ", finding, StringComparison.Ordinal);
        Assert.Contains(file, finding, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an empty corpus is a finding, never a clean tree")]
    public void An_empty_corpus_is_a_finding()
    {
        var finding = Assert.Single(Findings(new Dictionary<string, string>(StringComparer.Ordinal)));
        Assert.StartsWith("C0 ", finding, StringComparison.Ordinal);
    }

    private static List<string> Findings(IReadOnlyDictionary<string, string> corpus)
    {
        if (corpus.Count == 0) return ["C0 the corpus is empty; a walk over no file certifies nothing"];

        var findings = Pinned.Where(p => !corpus.ContainsKey(p)).Select(p => "C0 pinned file absent: " + p).ToList();

        var declarations = Sites(corpus, MarkerDeclaration);
        if (declarations is not [MarkerPath])
            findings.Add($"C1 the marker attribute is declared in [{string.Join(" ", declarations)}]; exactly one declaration is required, at {MarkerPath}");

        var readers = Sites(corpus, MarkerMetadataName);
        if (readers is not [ReaderPath])
            findings.Add($"C2 the marker's metadata name is written in [{string.Join(" ", readers)}]; exactly one site is required, at {ReaderPath}");

        foreach (var (walk, pinned) in Walks)
        {
            if (!corpus.TryGetValue(walk, out var text)) continue;
            var (code, literals) = Lex(text);
            var calls = code.Split(ReaderCall).Length - 1;
            if (calls != pinned)
                findings.Add($"C3 {walk} reaches {Reader} {calls} time(s); {pinned} are pinned");
            foreach (var stray in Strays(code))
                findings.Add($"C3 {walk} mentions '{stray}' in code that is not a member access on {Reader}");
            foreach (var spelt in literals.Where(Names))
                findings.Add($"C3 {walk} holds the string literal \"{spelt}\", which is the marker's name");
            if (text.Contains(ContainerName, StringComparison.OrdinalIgnoreCase))
                findings.Add($"C3 {walk} contains the literal {ContainerName} in some case; the container is recognised by its marker, never by its name");
        }

        var values = Sites(corpus, ValueDeclaration);
        if (values is not [ReaderPath])
            findings.Add($"C5 the container's value declaration is written in [{string.Join(" ", values)}]; exactly one site is required, at {ReaderPath}");

        if (corpus.TryGetValue(ReaderPath, out var reader))
        {
            var code = Lex(reader).Code;
            foreach (var fragment in Unforgeable.Where(f => !code.Contains(f, StringComparison.Ordinal)))
                findings.Add($"C6 {ReaderPath} no longer contains '{fragment}' in code");
        }

        return findings;
    }

    private static List<string> Sites(IReadOnlyDictionary<string, string> corpus, string needle) =>
        [.. corpus.Where(f => f.Value.Contains(needle, StringComparison.Ordinal)).Select(f => f.Key).Order(StringComparer.Ordinal)];

    private static bool Names(string literal) =>
        MarkerSpellings.Any(s => string.Equals(literal.Trim(), s, StringComparison.OrdinalIgnoreCase));

    private static List<string> Strays(string code)
    {
        var strays = new List<string>();
        foreach (Match m in Concept.Matches(code))
        {
            if (code.AsSpan(m.Index + m.Length).StartsWith(ReaderSuffix, StringComparison.Ordinal)) continue;
            var line = code[m.Index..];
            var end = line.IndexOf('\n');
            strays.Add((end < 0 ? line : line[..end]).Trim());
        }
        return strays;
    }

    private static (string Code, List<string> Literals) Lex(string text)
    {
        var code = new StringBuilder(text.Length);
        var literals = new List<string>();
        foreach (var token in CSharpSyntaxTree.ParseText(text).GetRoot().DescendantTokens())
        {
            Layout(code, token.LeadingTrivia);
            if (LiteralKinds.Contains(token.Kind())) literals.Add(token.ValueText);
            else if (!LiteralFenceKinds.Contains(token.Kind())) code.Append(token.Text);
            Layout(code, token.TrailingTrivia);
        }
        return (code.ToString(), literals);
    }

    private static void Layout(StringBuilder code, SyntaxTriviaList trivia)
    {
        foreach (var t in trivia)
            if (t.IsKind(SyntaxKind.WhitespaceTrivia) || t.IsKind(SyntaxKind.EndOfLineTrivia))
                code.Append(t.ToFullString());
    }

    private static Dictionary<string, string> LibraryCorpus()
    {
        var corpus = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var top in new[] { "src", "demo" })
        {
            var stack = new Stack<string>([System.IO.Path.Combine(LibraryTree.Root, top)]);
            while (stack.Count > 0)
            {
                var dir = stack.Pop();
                foreach (var file in Directory.GetFiles(dir, "*.cs"))
                    corpus[System.IO.Path.GetRelativePath(LibraryTree.Root, file).Replace('\\', '/')] =
                        File.ReadAllText(file).Replace("\r\n", "\n", StringComparison.Ordinal);
                foreach (var sub in Directory.GetDirectories(dir))
                    if (System.IO.Path.GetFileName(sub) is not ("bin" or "obj")) stack.Push(sub);
            }
        }
        return corpus;
    }
}
