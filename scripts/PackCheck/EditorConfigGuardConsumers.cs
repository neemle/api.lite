using static PackCheck.ConsumerKit;

namespace PackCheck;

// APIL-69: GenerateMSBuildEditorConfigFile set to a value other than true is refused with the named error PRECOMPILE008
// in every mode where the generators run, not only under ApiLitePreCompile: without the generated .editorconfig the
// standalone json.lite generator is not told to stand down, and its codecs and this package's collide (CS0101, CS0111).
// The plain build with the property false is pinned where its pin always was (ConfigGuardConsumers.NoSdkConfig); the
// builds here are the other modes of the guard: a value other than false, a project that does not run the generators
// (ApiLiteRuntimeOnly, and a project that gets the package through another project), which are not checked.
internal static class EditorConfigGuardConsumers
{
    internal static void OtherModes(ConsumerContext ctx)
    {
        OtherValue(ctx);
        RuntimeOnly(ctx);
        ThroughProjectReference(ctx);
    }

    // Any value other than true is refused, not only false.
    static void OtherValue(ConsumerContext ctx)
    {
        var run = Build(Consumer(ctx, "d-no-sdk-config-other"), ctx.Cache, "-p:GenerateMSBuildEditorConfigFile=maybe");
        if (run.Exit == 0 || !run.Output.Contains("error PRECOMPILE008", StringComparison.Ordinal)
            || run.Output.Contains("CS0111", StringComparison.Ordinal)
            || run.Output.Contains("CS0101", StringComparison.Ordinal))
            ctx.Failures.Add("CONSUMER_D_NO_SDK_CONFIG_OTHER a build with GenerateMSBuildEditorConfigFile=maybe did "
                + $"not fail with PRECOMPILE008 alone (exit {run.Exit}):\n" + Tail(run.Output));
        else Console.WriteLine("  consumer D with GenerateMSBuildEditorConfigFile=maybe: refused with PRECOMPILE008");
    }

    // A runtime-only project runs no generator, so it does not need the file.
    static void RuntimeOnly(ConsumerContext ctx)
    {
        var run = Build(
            Consumer(ctx, "b-no-sdk-config-runtime-only"), ctx.Cache,
            "-p:ApiLiteRuntimeOnly=true", "-p:GenerateMSBuildEditorConfigFile=false");
        if (run.Exit != 0 || run.Output.Contains("PRECOMPILE008", StringComparison.Ordinal))
            ctx.Failures.Add("CONSUMER_B_NO_SDK_CONFIG a runtime-only project (no generators) without the generated "
                + $"editorconfig was refused (exit {run.Exit}):\n" + Tail(run.Output));
        else Console.WriteLine("  consumer B without the generated editorconfig, runtime-only: build exit 0, silent");
    }

    // A project that gets the package through a project reference runs no generator either. The property is set in
    // that project's own file: on the command line it would reach the referenced project, which does run them.
    static void ThroughProjectReference(ConsumerContext ctx)
    {
        var dir = Path.Combine(ctx.Work, "e-no-sdk-config");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "Downstream.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework>"
            + "<GenerateMSBuildEditorConfigFile>false</GenerateMSBuildEditorConfigFile>"
            + "<NuGetAudit>false</NuGetAudit></PropertyGroup>"
            + "<ItemGroup><ProjectReference Include=\"../a/Consumer.csproj\" /></ItemGroup></Project>");
        File.Copy(Path.Combine(ctx.Work, "a", "nuget.config"), Path.Combine(dir, "nuget.config"));
        File.WriteAllText(
            Path.Combine(dir, "Downstream.cs"),
            "public static class Downstream { public static Neemle.ApiLite.Outcome<int> Value() => "
            + "PackConsumer.Probe.Ok(); }\n");
        var run = Build(dir, ctx.Cache);
        if (run.Exit != 0 || run.Output.Contains("PRECOMPILE008", StringComparison.Ordinal))
            ctx.Failures.Add("CONSUMER_E_NO_SDK_CONFIG a project that gets the package through a project reference, "
                + $"without the generated editorconfig, was refused (exit {run.Exit}):\n" + Tail(run.Output));
        else Console.WriteLine(
            "  consumer E without the generated editorconfig, package through a project: build exit 0, silent");
    }
}
