using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-271 AC4: the reader of a configured container over bytes answers as it does over a request. The other readers
// are compared through the builder (RestBodySourceTests).
[Trait("Layer", "Unit")]
public sealed class ByteEntryPointTests
{
    private static HttpRequest Request(byte[] body)
    {
        var request = new DefaultHttpContext().Request;
        request.ContentType = "application/json";
        request.Body = new MemoryStream(body);
        return request;
    }

    [Theory(DisplayName = "[APIL-271] AC4 a configured container is read from bytes as from a request")]
    [InlineData("""{"fields":{"a":"x","b":2}}""", ConfiguredMapBodyStatus.Supplied)]
    [InlineData("\uFEFF{\"fields\":{\"a\":1}}", ConfiguredMapBodyStatus.Supplied)]
    [InlineData("""{"other":1}""", ConfiguredMapBodyStatus.Absent)]
    [InlineData("""{"fields":null}""", ConfiguredMapBodyStatus.Absent)]
    [InlineData("", ConfiguredMapBodyStatus.Unreadable)]
    [InlineData("{", ConfiguredMapBodyStatus.Unreadable)]
    [InlineData("""{"fields":{"a":"\ud800"}}""", ConfiguredMapBodyStatus.Unreadable)]
    [InlineData("[1]", ConfiguredMapBodyStatus.NotAnObject)]
    [InlineData("""{"fields":{"a":[1]}}""", ConfiguredMapBodyStatus.Refused)]
    public async Task A_container_is_read_alike(string body, ConfiguredMapBodyStatus status)
    {
        var sent = RestBodyRuns.Utf8(body);

        var request = await ConfiguredMapBody.ReadAsync(Request(sent), "fields", false, false);
        var bytes = ConfiguredMapBody.Read(sent, "fields", false, false);

        Assert.Equal(status, request.Status);
        Assert.Equal((status, request.Refusal), (bytes.Status, bytes.Refusal));
        Assert.Equal(request.Value?.Keys, bytes.Value?.Keys);
    }

    [Fact(DisplayName = "[APIL-271] AC4 bytes that are no UTF-8 give no container")]
    public void Bytes_that_are_no_text_give_no_container() => Assert.Equal(
        ConfiguredMapBodyStatus.Unreadable, ConfiguredMapBody.Read([0xC3, 0x28], "fields", false, false).Status);

    [Fact(DisplayName = "[APIL-271] AC4 a byte entry point refuses a null array by name")]
    public void A_null_array_is_refused()
    {
        Assert.Throws<ArgumentNullException>(() => ConfiguredMapBody.Read(null!, "fields", false, false));
        Assert.Throws<ArgumentNullException>(() => RequiredBody.FindMessage(null!, "[{}]", false));
        Assert.Throws<ArgumentNullException>(() => RequiredBody.FindAll(null!, "[{}]", false));
        Assert.Throws<ArgumentNullException>(() => JsonLiteHttp.ReadBody<int>(null!));
    }
}
