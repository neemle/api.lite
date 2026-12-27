using System.Diagnostics;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-117: the pre-compile target hands the runner its options one a line, so a line break in a build property would
// be a further option that no property set. The package's own target runs here, in a project that stubs what it depends
// on and starts `true` in place of the runner.
[Trait("Layer", "Integration")]
public sealed class PreCompileOptionLineTests : IDisposable
{
    private readonly string directory =
        Directory.CreateTempSubdirectory("apilite-option-lines-").FullName;

    public void Dispose() => Directory.Delete(directory, recursive: true);

    [Theory(DisplayName = "[APIL-117] a line break in a build property stops the pre-compile before the runner reads "
        + "a second option")]
    [InlineData("ApiLiteValidationErrors", "list&#10;ApiLiteJson=stj")]
    [InlineData("ApiLiteValidationErrors", "list&#13;ApiLiteJson=stj")]
    [InlineData("ApiLitePublishValidation", "true&#13;&#10;ApiLiteJson=stj")]
    [InlineData("ApiLiteActorEnter", "global::App.Actor&#10;.Enter")]
    public void A_line_break_is_refused(string property, string value)
    {
        var (exit, output) = PreCompile(property, value);

        Assert.True(exit != 0, output);
        Assert.Contains("PRECOMPILE009", output, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-117] a value on one line, also one a line break only ends, reaches the runner")]
    [InlineData("list")]
    [InlineData("list&#10;")]
    public void One_line_is_forwarded(string value)
    {
        var (exit, output) = PreCompile("ApiLiteValidationErrors", value);

        Assert.True(exit == 0, output);
        var options = File.ReadAllLines(Path.Combine(directory, "obj", "apilite-precompile", "options.txt"));
        Assert.Contains("ApiLiteValidationErrors=list", options);
    }

    private (int Exit, string Output) PreCompile(string property, string value)
    {
        var targets = LibraryTree.Path("src", "Neemle.ApiLite", "assets", "Neemle.ApiLite.targets");
        var project = Path.Combine(directory, "Probe.proj");
        File.WriteAllText(project, $"""
            <Project>
              <PropertyGroup>
                <ApiLitePreCompile>true</ApiLitePreCompile>
                <IntermediateOutputPath>obj/</IntermediateOutputPath>
                <{property}>{value}</{property}>
              </PropertyGroup>
              <ItemGroup>
                <PackageReference Include="Neemle.ApiLite" />
              </ItemGroup>
              <Import Project="{targets}" />
              <PropertyGroup>
                <_ApiLiteRunnerDll>{targets}</_ApiLiteRunnerDll>
              </PropertyGroup>
              <Target Name="PrepareForBuild" />
              <Target Name="ResolveReferences" />
            </Project>
            """);

        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        string[] arguments =
            ["msbuild", project, "-t:ApiLitePreCompile", "-p:DOTNET_HOST_PATH=true", "-nologo", "-nr:false"];
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        using var process = BoundedProcess.Start(start, "the pre-compile target");
        Assert.True(process.WaitForExit(), "the pre-compile target timed out");
        return (process.ExitCode, process.Output);
    }
}
