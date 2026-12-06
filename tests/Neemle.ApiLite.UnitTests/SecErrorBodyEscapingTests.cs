using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, injection: text a caller or an action controls is written into a JSON body the library builds by
// hand (the REST error body) or through a writer (the JSON-RPC error). It must always land in ONE string value.
[Trait("Layer", "Unit")]
public sealed class SecErrorBodyEscapingTests
{
    public static TheoryData<string> HostileText => new()
    {
        "plain",
        "say \"hi\"",
        "back\\slash",
        "line\nbreak\r\n",
        "tab\there",
        "nul\0byte",
        "ctl\u0001\u001f",
        "\"},\"admin\":true,{\"x\":\"",
        "</script><img src=x onerror=alert(1)>",
        "\u2028\u2029",
        "é日本😀",
    };

    [Theory(DisplayName = "[SEC][UC-002] an action's error text is written as ONE JSON string, so hostile text "
                          + "cannot add a member or break out of the REST error body")]
    [MemberData(nameof(HostileText))]
    public async Task An_error_message_cannot_break_out_of_the_error_body(string message)
    {
        var result = ApiHelpers.ToResult(Outcome<string>.Invalid(message), value => Results.Ok(value));

        var captured = await CaptureAsync(result, Services());

        using var doc = JsonDocument.Parse(captured.Body);
        var member = Assert.Single(doc.RootElement.EnumerateObject());
        Assert.Equal("error", member.Name);
        Assert.Equal(message, member.Value.GetString());
        Assert.Equal(400, captured.StatusCode);
        Assert.StartsWith("application/json", captured.ContentType, StringComparison.Ordinal);
    }

    public static TheoryData<string, int> KindStatuses => new()
    {
        { "NotFound", 404 },
        { "Forbidden", 403 },
        { "Conflict", 409 },
        { "Invalid", 400 },
    };

    [Theory(DisplayName = "[SEC][UC-002] an error kind answers its own status and the body is exactly the message, "
                          + "so a denial is never turned into a success and nothing else (type, trace) is added")]
    [MemberData(nameof(KindStatuses))]
    public async Task Each_error_kind_answers_its_status_with_the_message_only(string kind, int status)
    {
        var outcome = kind switch
        {
            "NotFound" => Outcome<string>.NotFound("m"),
            "Forbidden" => Outcome<string>.Forbidden("m"),
            "Conflict" => Outcome<string>.Conflict("m"),
            _ => Outcome<string>.Invalid("m"),
        };

        var captured = await CaptureAsync(ApiHelpers.ToResult(outcome, value => Results.Ok(value)), Services());

        Assert.Equal(status, captured.StatusCode);
        Assert.Equal("{\"error\":\"m\"}", captured.Text);
    }

    [Fact(DisplayName = "[SEC][UC-004] the default refusals are constant bodies: 401 Unauthorized and 403 Forbidden "
                        + "reveal nothing about why")]
    public async Task The_default_refusals_are_constants()
    {
        var unauthorized = await CaptureAsync(ApiHelpers.Unauthorized(), Services());
        var forbidden = await CaptureAsync(ApiHelpers.Forbidden(), Services());

        Assert.Equal((401, "{\"error\":\"Unauthorized\"}"), (unauthorized.StatusCode, unauthorized.Text));
        Assert.Equal((403, "{\"error\":\"Forbidden\"}"), (forbidden.StatusCode, forbidden.Text));
    }

    [Theory(DisplayName = "[SEC][UC-008] an unknown JSON-RPC method name is echoed inside ONE escaped string of the "
                          + "error, never as markup of the answer")]
    [MemberData(nameof(HostileText))]
    public async Task An_unknown_method_name_is_echoed_as_one_escaped_string(string method)
    {
        var answer = await McpJsonRpc.Route(
            method, "1", () => "{}", () => "{}", () => Task.FromResult("{}"));

        using var doc = JsonDocument.Parse(answer);
        Assert.Equal(["error", "id", "jsonrpc"], doc.RootElement.EnumerateObject().Select(p => p.Name).Order());
        var error = doc.RootElement.GetProperty("error");
        Assert.Equal(-32601, error.GetProperty("code").GetInt32());
        Assert.Equal("Method not found: " + method, error.GetProperty("message").GetString());
    }

    private static IServiceProvider Services() => new ServiceCollection().AddLogging().BuildServiceProvider();
}
