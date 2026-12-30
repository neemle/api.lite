using System.Runtime.CompilerServices;

namespace Neemle.ApiLite.Tests;

// Several tests take as their references the assemblies loaded in the test process
// (GeneratorCompileHarness.LoadedAssemblyReferences) and write ASP.NET's Results in their fixtures. Which test loaded
// that assembly first depended on the order the tests ran in: when none had, those fixtures failed with CS0103
// (APIL-40, seen once the peer-read tests changed the order). It is loaded here before any test runs.
internal static class LoadedWebAssemblies
{
#pragma warning disable CA2255 // A test assembly, not a library an application loads.
    [ModuleInitializer]
    internal static void Load() => _ = typeof(Microsoft.AspNetCore.Http.Results).Assembly;
#pragma warning restore CA2255
}
