import pathlib, sys

root = pathlib.Path(sys.argv[1]) / "src/Neemle.ApiLite.Generator"


def sub(file, old, new):
    path = root / file
    text = path.read_text()
    assert text.count(old) == 1, (file, old, text.count(old))
    path.write_text(text.replace(old, new))


# M-AC5: a second place names a security attribute.
sub("ApiGenerator.cs", "    internal static string? QueryTypeOf(ITypeSymbol type)",
    "    internal static bool QaAuth(IMethodSymbol m) => HasAttr(m, ActionSecurity.AuthorizeAttribute);\n\n"
    "    internal static string? QueryTypeOf(ITypeSymbol type)")
# M-AC1: a second verb mapping.
sub("OpenApiGenerator.cs", "    private static ControllerDoc Read(",
    "    internal static string? QaVerb(AttributeData a) =>\n"
    "        a.ClassName() == \"Neemle.ApiLite.GetAttribute\" ? \"Get\" : null;\n\n"
    "    private static ControllerDoc Read(")
# Two spellings the boundary test is predicted NOT to see (a gap, not a required red).
(root / "QaEvasion.cs").write_text(
    "using Microsoft.CodeAnalysis;\n\nnamespace Neemle.ApiLite.Generator;\n\n"
    "internal static class QaEvasion\n{\n"
    "    internal const string Raw = \"\"\"Neemle.ApiLite.AuthorizeAttribute\"\"\";\n"
    "    internal static bool Simple(AttributeData a) => a.ClassSimpleName() == \"Authorize\" + \"Attribute\";\n"
    "}\n")
# M-AC3: the models of both read steps stop comparing by value.
sub("ApiGenerator.cs", "        internal EquatableArray<string> HookTokens =>",
    "        internal object QaStamp { get; } = new();\n\n        internal EquatableArray<string> HookTokens =>")
sub("OpenApiGenerator.cs", "        string? Schemes);\n    private sealed record RouteParam",
    "        string? Schemes)\n    {\n        internal object QaStamp { get; } = new();\n    }\n"
    "    private sealed record RouteParam")
