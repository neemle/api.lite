// APIL-19 FULL round 1 (reviewer artifact): section 803 provenance, placed unchanged but for path and namespace.
using System;
using System.Text.Json;
using Neemle.ApiLite;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class SecJsonTextBoundaryTests
{
    [Theory]
    [InlineData("\"\\ud800\"")]
    [InlineData("\"\\udfff\"")]
    [InlineData("\"\\ud800\\u0041\"")]
    [InlineData("\"\\udfff\\ud800\"")]
    [InlineData("{\"\\ud800\":0}")]
    [InlineData("{\"\\udfff\":0}")]
    [InlineData("{\"unused\":[{\"\\ud800\":0}]}")]
    [InlineData("{\"x\":\"\\ud800\",\"x\":\"valid\"}")]
    [InlineData("{\"x\":\"valid\",\"x\":\"\\ud800\"}")]
    public void Invalid_unicode_is_rejected_everywhere(string json)
    {
        using var doc = JsonDocument.Parse(json);

        Assert.False(JsonText.IsWellFormed(doc.RootElement));
    }

    [Theory]
    [InlineData("{\"value\":\"\\ud83d\\ude00\"}")]
    [InlineData("{\"\\ud83d\\ude00\":1}")]
    [InlineData("{\"value\":\"\\ufffd\"}")]
    [InlineData("{\"value\":\"\\u0000\"}")]
    [InlineData("{\"value\":\"\\\\ud800\"}")]
    [InlineData("{\"value\":\"\"}")]
    [InlineData("{\"\":null}")]
    public void Valid_unicode_is_accepted(string json)
    {
        using var doc = JsonDocument.Parse(json);

        Assert.True(JsonText.IsWellFormed(doc.RootElement));
    }

    [Fact]
    public void Invalid_utf8_in_property_name_is_rejected()
    {
        byte[] bytes = [0x7B, 0x22, 0xC3, 0x28, 0x22, 0x3A, 0x30, 0x7D];

        using var doc = JsonDocument.Parse(bytes);

        Assert.False(JsonText.IsWellFormed(doc.RootElement));
    }

    [Fact]
    public void Disposed_document_does_not_escape_as_an_exception()
    {
        var doc = JsonDocument.Parse("{\"value\":\"valid\"}");
        var element = doc.RootElement;

        doc.Dispose();

        Assert.False(JsonText.IsWellFormed(element));
    }
}
