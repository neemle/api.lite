// Provenance: item APIL-60, pass FULL, round 2, exchange Q2 (proposal Q2-10).
#pragma warning disable xUnit2013, xUnit2000, xUnit1026

using System;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Round2WriterNamesTests
{
    [Fact]
    public void Generic_write_call_is_not_silently_ignored()
    {
        const string source = """
w.WritePropertyName("Actual");
other.WritePropertyName<int>("Ghost");
""";

        Assert.Equal(
            new[] { "Actual", "Ghost" },
            JsonLiteWriters.Names(
                GeneratedText.Code(source)));
    }

    [Fact]
    public void Unreadable_generic_write_call_is_rejected()
    {
        const string source =
            "other.WritePropertyName<int>(variable);";

        Assert.Throws<InvalidOperationException>(
            () => JsonLiteWriters.Names(
                GeneratedText.Code(source)));
    }
}
