using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

// The stand-in peers: neutral generator assemblies a test compiles itself. They name no real library.
internal static class StandInPeer
{
    // A name no other loaded assembly has.
    public static string Unique(string name) => name + "_" + Guid.NewGuid().ToString("N")[..8];

    // "<name>.dll" in the folder, compiled from the source; each reference given replaces a platform assembly of the
    // same simple name.
    public static string Library(PeerWork work, string folder, string name, string code, params string[] references)
    {
        var replaced = references.Select(Path.GetFileNameWithoutExtension).Append(name).ToHashSet();
        var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !replaced.Contains(Path.GetFileNameWithoutExtension(p)));
        var compilation = CSharpCompilation.Create(
            name, [CSharpSyntaxTree.ParseText(code)],
            platform.Concat(references).Select(p => MetadataReference.CreateFromFile(p)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var path = Path.Combine(work.Folder(folder), name + ".dll");
        var result = compilation.Emit(path);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        return path;
    }

    // A generator whose Initialize is the given statements over the parameter context.
    public static string Initializing(
        PeerWork work, string folder, string name, string initialize, params string[] references) =>
        Library(work, folder, Unique(name), $$"""
            using System;
            using System.Linq;
            using Microsoft.CodeAnalysis;

            [Generator]
            public sealed class {{name}}Generator : IIncrementalGenerator
            {
                public void Initialize(IncrementalGeneratorInitializationContext context)
                {
                    {{initialize}}
                }
            }
            """, references);

    // A generator that runs the statements once over spc and compilation.
    public static string Running(
        PeerWork work, string folder, string name, string body, params string[] references) =>
        Initializing(work, folder, name, $$"""
            context.RegisterSourceOutput(context.CompilationProvider, static (spc, compilation) =>
            {
                {{body}}
            });
            """, references);

    // A generator that adds one fixed file.
    public static string Emitting(PeerWork work, string folder, string name, string text, string hint = "Peer.g.cs") =>
        Running(work, folder, name, $"spc.AddSource({Literal(hint)}, {Literal(text)});");

    public static string Literal(string text) => SymbolDisplay.FormatLiteral(text, quote: true);
}
