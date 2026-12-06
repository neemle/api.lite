using System.Text;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, input abuse and parameter pollution on a body an action reads itself (ConfiguredMapBody.ReadAsync):
// every body that is not an admitted container is a status the action answers in its own words, never an exception,
// and a refused or unreadable body carries no value the action could store.
[Trait("Layer", "Unit")]
public sealed class SecConfiguredMapBodyTests
{
    private static readonly string Deep = new string('[', 100) + new string(']', 100);

    public static TheoryData<string, ConfiguredMapBodyStatus> Statuses => new()
    {
        { """{"fields":{"a":1,"b":"x","c":true,"d":null}}""", ConfiguredMapBodyStatus.Supplied },
        { """{"name":"n"}""", ConfiguredMapBodyStatus.Absent },
        { """{"fields":null}""", ConfiguredMapBodyStatus.Absent },
        { "", ConfiguredMapBodyStatus.Unreadable },
        { """{"fields":{"a":""", ConfiguredMapBodyStatus.Unreadable },
        { """{"fields":{"a":1},}""", ConfiguredMapBodyStatus.Unreadable },
        { """{"fields":""" + Deep + "}", ConfiguredMapBodyStatus.Unreadable },
        { "[1]", ConfiguredMapBodyStatus.NotAnObject },
        { "42", ConfiguredMapBodyStatus.NotAnObject },
        { """{"fields":{"a":["x"]}}""", ConfiguredMapBodyStatus.Refused },
        { """{"fields":{"a":{"b":1}}}""", ConfiguredMapBodyStatus.Refused },
        { """{"fields":{"a":1,"a":2}}""", ConfiguredMapBodyStatus.Refused },
        { """{"fields":[1]}""", ConfiguredMapBodyStatus.Refused },
    };

    [Theory(DisplayName = "[SEC][UC-013] a body that is malformed, not an object, or carries a non-scalar, repeated or "
                          + "mistyped container is a status the action answers: nothing throws, and only an admitted "
                          + "container is Supplied")]
    [MemberData(nameof(Statuses))]
    public async Task Each_body_is_a_status_and_only_an_admitted_container_is_supplied(
        string body, ConfiguredMapBodyStatus expected)
    {
        var read = await ConfiguredMapBody.ReadAsync(Request(Encoding.UTF8.GetBytes(body)), "fields", false, false);

        Assert.Equal(expected, read.Status);
        Assert.Equal(expected == ConfiguredMapBodyStatus.Supplied, read.Value is not null);
        Assert.Equal(expected == ConfiguredMapBodyStatus.Refused, read.Refusal is not null);
    }

    [Fact(DisplayName = "[SEC][UC-013] a body that is not valid UTF-8 is Unreadable, not an exception, whether the bad "
                        + "bytes are in a value or in a key")]
    public async Task A_body_that_is_not_utf8_is_unreadable()
    {
        var valueHead = Encoding.ASCII.GetBytes("{\"fields\":{\"a\":\"x");
        byte[] inValue = [.. valueHead, 0xC3, 0x28, (byte)'"', (byte)'}', (byte)'}'];
        byte[] inKey = [.. Encoding.ASCII.GetBytes("{\"fields\":{\"a"), 0xFF, .. Encoding.ASCII.GetBytes("\":1}}")];

        var value = await ConfiguredMapBody.ReadAsync(Request(inValue), "fields", false, false);
        var key = await ConfiguredMapBody.ReadAsync(Request(inKey), "fields", false, false);

        Assert.Equal(ConfiguredMapBodyStatus.Unreadable, value.Status);
        Assert.Equal(ConfiguredMapBodyStatus.Unreadable, key.Status);
    }

    private static HttpRequest Request(byte[] body)
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Body = new MemoryStream(body);
        return ctx.Request;
    }
}
