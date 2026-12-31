namespace PackCheck;

internal static class Matrix
{
    public static void Run(string root, string nupkg, string version, string composer, string roslyn, string jsonLite, List<string> failures)
    {
        var work = Path.Combine(Path.GetTempPath(), "apilite-packcheck-" + Guid.NewGuid().ToString("N"));
        var feed = Path.Combine(work, "feed");
        var cache = Path.Combine(work, "packages");
        Directory.CreateDirectory(feed);
        File.Copy(nupkg, Path.Combine(feed, Path.GetFileName(nupkg)));
        var ctx = new ConsumerContext(root, work, feed, cache, version, composer, roslyn, jsonLite, failures);
        try
        {
            RunArms(ctx);
        }
        catch (ConsumerBuildDeadline expired)
        {
            failures.Add(expired.Message);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // The arms in the order the matrix has always run them: each builds its own consumers and adds its failures.
    private static void RunArms(ConsumerContext ctx)
    {
        var a = DefaultConsumers.A(ctx);
        DefaultConsumers.B(ctx);
        DefaultConsumers.C(ctx);
        DefaultConsumers.F(ctx);

        StandDownConsumers.D(ctx, a);
        StandDownConsumers.DNoComposer(ctx);
        StandDownConsumers.Alias(ctx);
        StandDownConsumers.Late(ctx);

        ConfigGuardConsumers.GlobalConfig(ctx);
        ConfigGuardConsumers.NoSdkConfig(ctx);
        ConfigGuardConsumers.ConfigDisabled(ctx);
        ConfigGuardConsumers.GlobalMixed(ctx);
        ConfigGuardConsumers.ExplicitConfig(ctx);
        ConfigGuardConsumers.FlipOutput(ctx);
        ConfigGuardConsumers.OnTwice(ctx);

        StandDownConsumers.StrictBare(ctx);
        var e = DefaultConsumers.E(ctx, a);
        DefaultConsumers.G(ctx);

        PeerConsumers.PeerAdded(ctx);
        PeerConsumers.Materialized(ctx);
        PeerConsumers.UncheckedPragma(ctx);
        ValidationConsumers.Validation(ctx);
        PeerReadArms.Run(ctx);

        StandDownConsumers.RuntimeOnlyWithPreCompile(ctx, e);
        StandDownConsumers.RunnerProbes(ctx);
    }
}
