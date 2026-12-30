using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

// The one inventory of the use-case checks of APIL-73: the display name of every [Fact] and [Theory] written in the
// covered test folders of a project, read from the attribute where it is written. Nothing is joined to the built
// assembly, so a class of any kind counts and only what a covered file holds counts. A name it cannot read fails.
internal static class UseCaseInventory
{
    // What the files rely on beside their own using directives, as their projects compile them.
    private const string ProjectUsings = """
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Net.Http;
        global using System.Threading;
        global using System.Threading.Tasks;
        global using Neemle.ApiLite;
        """;

    // The symbols this file is compiled with, which are the ones its project compiles the covered files with: a test or a
    // name behind #if is read as the built assembly holds it.
    private static readonly string[] Symbols =
    [
#if NET
        "NET",
#endif
#if NETCOREAPP
        "NETCOREAPP",
#endif
#if NET5_0_OR_GREATER
        "NET5_0_OR_GREATER",
#endif
#if NET6_0_OR_GREATER
        "NET6_0_OR_GREATER",
#endif
#if NET7_0_OR_GREATER
        "NET7_0_OR_GREATER",
#endif
#if NET8_0_OR_GREATER
        "NET8_0_OR_GREATER",
#endif
#if NET9_0_OR_GREATER
        "NET9_0_OR_GREATER",
#endif
#if NET10_0_OR_GREATER
        "NET10_0_OR_GREATER",
#endif
#if NETCOREAPP1_0_OR_GREATER
        "NETCOREAPP1_0_OR_GREATER",
#endif
#if NETCOREAPP1_1_OR_GREATER
        "NETCOREAPP1_1_OR_GREATER",
#endif
#if NETCOREAPP2_0_OR_GREATER
        "NETCOREAPP2_0_OR_GREATER",
#endif
#if NETCOREAPP2_1_OR_GREATER
        "NETCOREAPP2_1_OR_GREATER",
#endif
#if NETCOREAPP2_2_OR_GREATER
        "NETCOREAPP2_2_OR_GREATER",
#endif
#if NETCOREAPP3_0_OR_GREATER
        "NETCOREAPP3_0_OR_GREATER",
#endif
#if NETCOREAPP3_1_OR_GREATER
        "NETCOREAPP3_1_OR_GREATER",
#endif
#if NET10_0
        "NET10_0",
#endif
#if DEBUG
        "DEBUG",
#endif
#if RELEASE
        "RELEASE",
#endif
#if TRACE
        "TRACE",
#endif
    ];

    internal static string[] DisplayNames(string project)
    {
        var options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview)
            .WithPreprocessorSymbols(Symbols);
        var trees = Directory.EnumerateDirectories(Path.Combine(LibraryTree.Root, project))
            .Where(folder => Covered(Path.GetFileName(folder)))
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            .Order(StringComparer.Ordinal)
            .Select(file => CSharpSyntaxTree.ParseText(File.ReadAllText(file), options, file))
            .ToArray();
        // No compile check: this is no fixture but the suite's own sources, which the build compiles. They are read
        // here with a part of their references, for their display names, and Written asserts each name resolves.
        var compilation = CSharpCompilation.Create(
            "UseCaseInventory",
            [.. trees, CSharpSyntaxTree.ParseText(ProjectUsings, options)],
            GeneratorCompileHarness.PlatformReferencesWith([typeof(FactAttribute).Assembly.Location]));
        return [.. trees.SelectMany(tree => Written(tree, compilation.GetSemanticModel(tree)))];
    }

    private static IEnumerable<string> Written(SyntaxTree tree, SemanticModel model)
    {
        Assert.DoesNotContain(tree.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        foreach (var attribute in tree.GetRoot().DescendantNodes().OfType<AttributeSyntax>())
        {
            var argument = attribute.ArgumentList?.Arguments
                .FirstOrDefault(a => a.NameEquals?.Name.Identifier.ValueText == "DisplayName");
            if (argument is null) continue;
            var type = model.GetTypeInfo(attribute).Type;
            var at = attribute.GetLocation().GetLineSpan().ToString();
            Assert.True(type is not null and not IErrorTypeSymbol, "an attribute the check cannot resolve, " + at);
            if (!IsTest(type)) continue;
            var name = model.GetConstantValue(argument.Expression).Value as string;
            Assert.True(name is not null, "a display name the check cannot read, " + at);
            yield return name!;
        }
    }

    private static bool IsTest(ITypeSymbol? type) =>
        type is not null && (type.ToDisplayString() == "Xunit.FactAttribute" || IsTest(type.BaseType));

    private static bool Covered(string folder) =>
        folder.StartsWith("Auth", StringComparison.Ordinal) || folder is "OpenApiValidity" or "CurrentUserIdentifier";
}
