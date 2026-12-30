using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;

namespace Neemle.ApiLite.Tests;

// A generated fixture: compiled, checked for generator errors, loaded, and its module constructor run.
internal static class GeneratedFixture
{
    // What a fixture that registers with the runtime compiles against: the platform, the runtime and the harness.
    internal static MetadataReference[] HostReferences() => GeneratorCompileHarness.PlatformReferencesWith(
        new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.Tests.dll" }
            .Select(file => Path.Combine(AppContext.BaseDirectory, file)));

    internal static GeneratorCompileHarness.Outcome Generate(
        string assemblyName, string source, params IIncrementalGenerator[] generators) =>
        Generate(assemblyName, source, BuildProperties.None, generators);

    internal static GeneratorCompileHarness.Outcome Generate(
        string assemblyName, string source, BuildProperties properties, params IIncrementalGenerator[] generators)
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(assemblyName, source, HostReferences(), uniqueName: false),
            properties, generators);
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        return run;
    }

    internal static Assembly Load(GeneratorCompileHarness.Outcome run)
    {
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }
}
