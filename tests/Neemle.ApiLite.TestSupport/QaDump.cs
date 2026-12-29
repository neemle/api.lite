using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Neemle.ApiLite.Tests;

// THROWAWAY (APIL-217 QA): writes what every harness run generated, so two generator versions can be compared.
internal static class QaDump
{
    internal static void Write(
        CSharpCompilation compilation, GeneratorDriverRunResult result, string prefix = "")
    {
        var input = new StringBuilder(compilation.AssemblyName).Append('\u0001');
        foreach (var tree in compilation.SyntaxTrees) input.Append(tree.ToString()).Append('\u0001');
        var output = new StringBuilder();
        foreach (var r in result.Results.OrderBy(x => x.Generator.GetGeneratorType().FullName, StringComparer.Ordinal))
        {
            var name = r.Generator.GetGeneratorType().Name;
            input.Append(name).Append(',');
            output.Append("== ").AppendLine(name);
            if (r.Exception is { } e) output.AppendLine("QAEXCEPTION " + e.GetType().Name + " " + e.Message);
            if (!r.GeneratedSources.IsDefault)
                foreach (var s in r.GeneratedSources.OrderBy(x => x.HintName, StringComparer.Ordinal))
                    output.Append("-- ").AppendLine(s.HintName).AppendLine(s.SourceText.ToString());
            if (!r.Diagnostics.IsDefault)
                foreach (var d in r.Diagnostics.Select(x => x.ToString()).Order(StringComparer.Ordinal))
                    output.AppendLine("DIAG " + d);
        }
        var text = Normal(output.ToString());
        var folder = Path.Combine(LibraryTree.Root, ".dev-temp", "qa-dump");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, prefix + Hash(Normal(input.ToString())) + "_" + Hash(text) + ".txt");
        try
        {
            using var stream = new FileStream(file, FileMode.CreateNew);
            stream.Write(Encoding.UTF8.GetBytes(text));
        }
        catch (IOException) when (File.Exists(file))
        {
        }
    }

    private static string Normal(string text) => Regex.Replace(text, "[0-9a-fA-F]{32,}", "G");

    private static string Hash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..20];
}
