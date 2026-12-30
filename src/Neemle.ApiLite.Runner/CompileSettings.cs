using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Neemle.ApiLite.Runner;

// The parse and compilation settings the compiler would have, read from the options the target passes.
internal static class CompileSettings
{
    public static string AssemblyName(Dictionary<string, string> o) =>
        o.GetValueOrDefault("AssemblyName") is { Length: > 0 } name ? name : "ApiLitePreCompile";

    public static CSharpParseOptions Parse(Dictionary<string, string> o)
    {
        var language = LanguageVersion.Latest;
        if (o.TryGetValue("LangVersion", out var lang) && lang.Length > 0
            && !LanguageVersionFacts.TryParse(lang, out language))
            language = LanguageVersion.Latest;
        var symbols = Split(o, "DefineConstants", ';', ',', ' ');
        var documentation = IsTrue(o, "GenerateDocumentationFile")
            ? DocumentationMode.Diagnose
            : DocumentationMode.None;
        var parse = new CSharpParseOptions(language, documentation, SourceCodeKind.Regular, symbols);
        var interceptors = string.Join(";", Split(o, "InterceptorsNamespaces", ';'));
        return interceptors.Length == 0
            ? parse
            : parse.WithFeatures(new[]
            {
                new KeyValuePair<string, string>("InterceptorsNamespaces", interceptors),
                new KeyValuePair<string, string>("InterceptorsPreviewNamespaces", interceptors),
            });
    }

    public static CSharpCompilationOptions Compilation(Dictionary<string, string> o)
    {
        var kind = (o.GetValueOrDefault("OutputType") ?? "Library") switch
        {
            "Exe" => OutputKind.ConsoleApplication,
            "WinExe" => OutputKind.WindowsApplication,
            _ => OutputKind.DynamicallyLinkedLibrary,
        };
        var nullable = (o.GetValueOrDefault("Nullable") ?? "").ToLowerInvariant() switch
        {
            "enable" => NullableContextOptions.Enable,
            "warnings" => NullableContextOptions.Warnings,
            "annotations" => NullableContextOptions.Annotations,
            _ => NullableContextOptions.Disable,
        };
        return new CSharpCompilationOptions(
            kind, nullableContextOptions: nullable, allowUnsafe: IsTrue(o, "AllowUnsafeBlocks"));
    }

    static string[] Split(Dictionary<string, string> o, string key, params char[] separators) =>
        (o.GetValueOrDefault(key) ?? "").Split(separators, StringSplitOptions.RemoveEmptyEntries);

    static bool IsTrue(Dictionary<string, string> o, string key) =>
        o.TryGetValue(key, out var v) && v.Equals("true", StringComparison.OrdinalIgnoreCase);
}
