using static PackCheck.ConsumerKit;

namespace PackCheck;

// APIL-69: GenerateMSBuildEditorConfigFile set to a value other than true is refused with the named error PRECOMPILE008
// in every mode where the generators run, not only under ApiLitePreCompile: without the generated .editorconfig the
// standalone json.lite generator is not told to stand down, and its codecs and this package's collide (CS0101, CS0111).
// A project that does not run the generators (ApiLiteRuntimeOnly) is not checked.
internal static class EditorConfigGuardConsumers
{
    internal static void EveryMode(ConsumerContext ctx)
    {
        var failures = ctx.Failures;
        var plain = Consumer(ctx, "d-no-sdk-config-every-mode");
        var plainRun = Build(plain, ctx.Cache, "-p:GenerateMSBuildEditorConfigFile=false");
        if (plainRun.Exit == 0 || !plainRun.Output.Contains("error PRECOMPILE008", StringComparison.Ordinal)
            || plainRun.Output.Contains("CS0111", StringComparison.Ordinal)
            || plainRun.Output.Contains("CS0101", StringComparison.Ordinal))
            failures.Add("CONSUMER_D_NO_SDK_CONFIG_PLAIN a build without pre-compile and without the generated "
                + "editorconfig did not fail with PRECOMPILE008 alone "
                + $"(exit {plainRun.Exit}):\n" + Tail(plainRun.Output));
        else Console.WriteLine(
            "  consumer D without the generated editorconfig, no pre-compile: refused with PRECOMPILE008");

        var runtimeOnly = Consumer(ctx, "b-no-sdk-config-runtime-only");
        var runtimeRun = Build(
            runtimeOnly, ctx.Cache, "-p:ApiLiteRuntimeOnly=true", "-p:GenerateMSBuildEditorConfigFile=false");
        if (runtimeRun.Exit != 0 || runtimeRun.Output.Contains("PRECOMPILE008", StringComparison.Ordinal))
            failures.Add("CONSUMER_B_NO_SDK_CONFIG a runtime-only project (no generators) without the generated "
                + $"editorconfig was refused (exit {runtimeRun.Exit}):\n" + Tail(runtimeRun.Output));
        else Console.WriteLine("  consumer B without the generated editorconfig, runtime-only: build exit 0, silent");
    }
}
