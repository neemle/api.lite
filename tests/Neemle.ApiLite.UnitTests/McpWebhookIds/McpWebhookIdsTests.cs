using System.Reflection;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class McpWebhookIdsTests
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
    private const string HeaderSafe = "^[A-Za-z0-9_-]+$";

    private static readonly byte[] Sequential = Convert.FromHexString("000102030405060708090a0b0c0d0e0f");
    private static readonly byte[] PlusSlash = Convert.FromHexString("fbfbfbfbfbfbfbfbfbfbfbfbfbfbfbfb");
    private static readonly byte[] AllOnes = Convert.FromHexString("ffffffffffffffffffffffffffffffff");

    private static readonly string[] AlphabetCover =
    [
        "00108310518720928b30d38f41149350", "5565d865a6dc75e7e08628e49669e8a4",
        "aabb2dbafc31cb3d35db7e39ebbf3df8", "fffffffffffffffffffffffffffffffc",
    ];

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC1 a fixed byte pattern from the injected source gives the golden "
        + "id, each id from a source of its own")]
    public void A_fixed_pattern_gives_the_golden_id()
    {
        Assert.Equal("msg_AAECAwQFBgcICQoLDA0ODw", McpWebhookIds.NewWebhookId(new FakeRandomSource(Sequential)));
        Assert.Equal("msg_-_v7-_v7-_v7-_v7-_v7-w", McpWebhookIds.NewWebhookId(new FakeRandomSource(PlusSlash)));
        Assert.Equal("msg______________________w", McpWebhookIds.NewWebhookId(new FakeRandomSource(AllOnes)));
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC1 the source is asked for exactly 16 bytes, once per id, and the "
        + "injected source is the one used")]
    public void The_injected_source_is_asked_for_sixteen_bytes_once_per_call()
    {
        var source = new FakeRandomSource(Sequential, PlusSlash);

        var first = McpWebhookIds.NewWebhookId(source);
        Assert.Equal([16], source.Requested);

        var second = McpWebhookIds.NewWebhookId(source);
        Assert.Equal([16, 16], source.Requested);
        Assert.NotEqual(first, second);
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC1 the id is the encoding of exactly the bytes the source gave")]
    public void The_id_decodes_to_the_source_bytes()
    {
        var id = McpWebhookIds.NewWebhookId(new FakeRandomSource(Sequential));

        var encoded = id["msg_".Length..].Replace('-', '+').Replace('_', '/') + "==";
        Assert.Equal(Sequential, Convert.FromBase64String(encoded));
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC1 NewWebhookId takes the source and nothing else, so no event id "
        + "can reach the result")]
    public void The_only_input_is_the_source()
    {
        const BindingFlags All = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic
            | BindingFlags.DeclaredOnly;

        var methods = typeof(McpWebhookIds).GetMethods(All).Where(m => m.Name == "NewWebhookId").ToArray();

        var only = Assert.Single(methods);
        Assert.Equal(new[] { typeof(McpRandomSource) }, only.GetParameters().Select(p => p.ParameterType));
    }

    [Fact(DisplayName = "[APIL-176] AC1 a missing source is an ArgumentNullException")]
    public void A_missing_source_is_refused()
    {
        Assert.Throws<ArgumentNullException>(() => McpWebhookIds.NewWebhookId(null!));
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 header-safe ids: every character of the alphabet a source can "
        + "produce is in A-Z a-z 0-9 _ -, so no dot, no whitespace, no control character")]
    public void Ids_use_only_the_header_safe_alphabet()
    {
        var source = new FakeRandomSource([.. AlphabetCover.Select(Convert.FromHexString)]);

        var ids = AlphabetCover.Select(_ => McpWebhookIds.NewWebhookId(source)).ToArray();

        Assert.All(ids, id => Assert.Matches(HeaderSafe, id));
        Assert.All(ids, id => Assert.Equal(26, id.Length));
        var seen = string.Concat(ids.Select(id => id["msg_".Length..])).Distinct().Order().ToArray();
        Assert.Equal(Alphabet.Order().ToArray(), seen);
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 header-safe ids: 64 ids from the default source all match "
        + "^[A-Za-z0-9_-]+$ (a shape check, not a collision claim)")]
    public void Default_source_ids_match_the_header_safe_shape()
    {
        var ids = Enumerable.Range(0, 64).Select(_ => McpWebhookIds.NewWebhookId(McpRandomSource.Default)).ToArray();

        Assert.All(ids, id => Assert.Matches(HeaderSafe, id));
        Assert.All(ids, id => Assert.StartsWith("msg_", id, StringComparison.Ordinal));
        Assert.All(ids, id => Assert.DoesNotContain('.', id));
    }
}
