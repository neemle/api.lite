using System.Text.RegularExpressions;
using static PackCheck.ConsumerKit;

namespace PackCheck;

// The consumers that set ApiLitePreCompile through a configuration file or a property the package guards: PRECOMPILE007
// (a .globalconfig, an explicit config), PRECOMPILE008 (no generated editorconfig), the flip and the twice-on control.
internal static class ConfigGuardConsumers
{
    internal static void GlobalConfig(ConsumerContext ctx)
    {
        var cache = ctx.Cache;
        var failures = ctx.Failures;
        // APIL-44 (DEV-authored): ApiLitePreCompile is an MSBuild property only. The key in a .globalconfig, with
        // either value, fails the build with PRECOMPILE007 before the compiler runs (no silent empty build, no
        // output twice); a build with no such file is the control (consumers A to G), and the file the SDK
        // generates from the property under pre-compile (consumer D) is not refused.
        // The key is refused with either separator an analyzer-config file accepts: = and :.
        foreach (var (separator, name) in new[] { (" = ", "eq"), (":", "colon") })
        foreach (var configured in new[] { "true", "false" })
        {
            var guarded = Consumer(ctx, $"d-guard-{name}-{configured}");
            File.WriteAllText(Path.Combine(guarded, ".globalconfig"),
                "is_global = true\nglobal_level = 1000000\n"
                + $"build_property.ApiLitePreCompile{separator}{configured}\n");
            var guardRun = Build(guarded, cache);
            if (guardRun.Exit == 0 || !guardRun.Output.Contains("error PRECOMPILE007", StringComparison.Ordinal))
                failures.Add("CONSUMER_D_GLOBALCONFIG a .globalconfig that sets "
                    + $"build_property.ApiLitePreCompile{separator}{configured} "
                    + $"did not fail the build with PRECOMPILE007 (exit {guardRun.Exit}):\n"
                    + Tail(guardRun.Output));
            else Console.WriteLine("  consumer D .globalconfig with "
                + $"build_property.ApiLitePreCompile{separator}{configured}: refused with PRECOMPILE007");
        }
    }

    internal static void NoSdkConfig(ConsumerContext ctx)
    {
        var cache = ctx.Cache;
        var failures = ctx.Failures;
        // APIL-44 (DEV-authored): the package hands ApiLitePreCompile to the compiler through the SDK-generated
        // editorconfig. Without it a pre-compile build would have the runner and the compiler write the same
        // files, so it fails with PRECOMPILE008 and not with duplicate declarations. Since APIL-69 the same property
        // alone, without pre-compile, fails with PRECOMPILE008 too (the standalone json.lite generator is not told to
        // stand down either), and a runtime-only project is not refused: EditorConfigGuardConsumers.
        var noConfig = Consumer(ctx, "d-no-sdk-config");
        var noConfigRun = Build(
            noConfig, cache, "-p:ApiLitePreCompile=true", "-p:GenerateMSBuildEditorConfigFile=false");
        if (noConfigRun.Exit == 0 || !noConfigRun.Output.Contains("error PRECOMPILE008", StringComparison.Ordinal)
            || noConfigRun.Output.Contains("CS0111", StringComparison.Ordinal)
            || noConfigRun.Output.Contains("CS0101", StringComparison.Ordinal))
            failures.Add("CONSUMER_D_NO_SDK_CONFIG pre-compile without the generated editorconfig did not "
                + $"fail with PRECOMPILE008 alone (exit {noConfigRun.Exit}):\n" + Tail(noConfigRun.Output));
        else Console.WriteLine("  consumer D without the generated editorconfig: refused with PRECOMPILE008");
        var noConfigPlain = Consumer(ctx, "d-no-sdk-config-plain");
        var plainRun = Build(noConfigPlain, cache, "-p:GenerateMSBuildEditorConfigFile=false");
        if (plainRun.Exit == 0 || !plainRun.Output.Contains("error PRECOMPILE008", StringComparison.Ordinal)
            || plainRun.Output.Contains("CS0111", StringComparison.Ordinal)
            || plainRun.Output.Contains("CS0101", StringComparison.Ordinal))
            failures.Add("CONSUMER_D_NO_SDK_CONFIG_PLAIN a build without pre-compile and without the generated "
                + $"editorconfig did not fail with PRECOMPILE008 alone (exit {plainRun.Exit}):\n"
                + Tail(plainRun.Output));
        else Console.WriteLine(
            "  consumer D without the generated editorconfig, no pre-compile: refused with PRECOMPILE008");
        EditorConfigGuardConsumers.OtherModes(ctx);
    }

    // TL h1 reviewer arm, unchanged.
    internal static void ConfigDisabled(ConsumerContext ctx)
    {
        var cache = ctx.Cache;
        var failures = ctx.Failures;
            var consumer = Consumer(ctx, "d-config-disabled");
            var run = Build(consumer, cache,
                "-p:ApiLitePreCompile=true",
                "-p:GenerateMSBuildEditorConfigFile=disabled");

            if (run.Exit == 0 ||
                !run.Output.Contains("error PRECOMPILE008", StringComparison.Ordinal))
                failures.Add("CONSUMER_D_CONFIG_DISABLED expected PRECOMPILE008:\n"
                    + Tail(run.Output));
    }

    // TL h1 reviewer arm, unchanged.
    internal static void GlobalMixed(ConsumerContext ctx)
    {
        var cache = ctx.Cache;
        var failures = ctx.Failures;
        foreach (var (property, configured) in new[]
        {
            ("false", "true"),
            ("true", "false"),
        })
        {
            var consumer = Consumer(ctx, "d-global-mixed-" + property);

            File.WriteAllText(Path.Combine(consumer, ".globalconfig"),
                "is_global = true\r\n"
                + "global_level = 1000000\r\n"
                + "\tBuIlD_PrOpErTy.ApIlItEpReCoMpIlE\t=\t"
                + configured + "\r\n");

            var run = Build(consumer, cache, "-p:ApiLitePreCompile=" + property);
            if (run.Exit == 0 ||
                !run.Output.Contains("error PRECOMPILE007", StringComparison.Ordinal))
                failures.Add("CONSUMER_D_GLOBAL_MIXED expected PRECOMPILE007 for "
                    + property + "/" + configured + ":\n" + Tail(run.Output));
        }
    }

    // TL i1 reviewer arms, unchanged (the CONSUMER_D_LATER_PROPERTY arm was not reproduced and is not carried).
    internal static void ExplicitConfig(ConsumerContext ctx)
    {
        var cache = ctx.Cache;
        var failures = ctx.Failures;
            var consumer = Consumer(ctx, "d-explicit-config");
            File.WriteAllText(Path.Combine(consumer, "external.globalconfig"),
                "is_global = true\n"
                + "global_level = 1000000\n"
                + "build_property.ApiLitePreCompile = true\n");
            File.WriteAllText(Path.Combine(consumer, "Directory.Build.targets"), """
                <Project>
                  <ItemGroup>
                    <EditorConfigFiles Include="$(MSBuildProjectDirectory)/external.globalconfig" />
                  </ItemGroup>
                </Project>
                """);

            var run = Build(consumer, cache);
            if (run.Exit == 0 ||
                !run.Output.Contains("error PRECOMPILE007", StringComparison.Ordinal))
                failures.Add("CONSUMER_D_EXPLICIT_CONFIG expected PRECOMPILE007:\n"
                    + Tail(run.Output));
    }

    internal static void FlipOutput(ConsumerContext ctx)
    {
        var cache = ctx.Cache;
        var failures = ctx.Failures;
            var consumer = Consumer(ctx, "d-flip-output");
            var on = Build(consumer, cache,
                "-p:ApiLitePreCompile=true",
                "-p:ApiLitePreCompileOutputPath=precompiled");
            if (on.Exit != 0)
                failures.Add("CONSUMER_D_FLIP_OUTPUT setup failed:\n" + Tail(on.Output));

            var off = Build(consumer, cache,
                "-p:ApiLitePreCompile=false",
                "-p:ApiLitePreCompileOutputPath=precompiled");
            if (off.Exit != 0)
                failures.Add("CONSUMER_D_FLIP_OUTPUT expected a green build after "
                    + "switching off pre-compile:\n" + Tail(off.Output));
    }

    // DEV control: the mode on twice with the output directory inside the project stays green.
    internal static void OnTwice(ConsumerContext ctx)
    {
        var cache = ctx.Cache;
        var failures = ctx.Failures;
            var twice = Consumer(ctx, "d-on-twice");
            foreach (var attempt in new[] { 1, 2 })
            {
                var again = Build(twice, cache,
                    "-p:ApiLitePreCompile=true",
                    "-p:ApiLitePreCompileOutputPath=precompiled");
                if (again.Exit != 0)
                    failures.Add($"CONSUMER_D_FLIP_OUTPUT control: pre-compile on, build {attempt} of 2, failed:\n"
                        + Tail(again.Output));
            }
    }
}
