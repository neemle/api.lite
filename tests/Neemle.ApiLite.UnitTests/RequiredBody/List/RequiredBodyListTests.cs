using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-127: in list mode a required member left out, or null where its type has none, is an entry of errors.
[Trait("Layer", "Unit")]
public sealed class RequiredBodyListTests
{
    // name and size are required members of the body; lines is a list of objects that require sku.
    private const string Shape =
        """[{"name":[3,-1],"size":[3,-1],"lines":[2,1]},[2,2],{"sku":[3,-1]}]""";

    private static HttpRequest Request(string body)
    {
        var context = new DefaultHttpContext();
        context.Request.ContentType = "application/json";
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        return context.Request;
    }

    [Fact(DisplayName = "[APIL-127] every missing or null member is found, in the order the walk meets them")]
    public async Task Every_member_is_found()
    {
        var found = await RequiredBody.FindAllAsync(
            Request("""{"size":null,"lines":[{"sku":"s"},{},null]}"""), Shape, false);

        Assert.Equal(
            [
                new ValidationError("name", "required", "name is required"),
                new ValidationError("size", "required", "size must not be null"),
                new ValidationError("lines[2]", "required", "lines[2] must not be null"),
                new ValidationError("lines[1].sku", "required", "lines[1].sku is required"),
            ],
            found);
    }

    [Fact(DisplayName = "[APIL-127] the single answer is the first entry of the list")]
    public async Task The_single_answer_is_the_first_entry()
    {
        var found = await RequiredBody.FindAsync(Request("""{"size":null}"""), Shape, false);

        Assert.Equal(ValidationResponse.ErrorBody("name is required"), found);
    }

    [Theory(DisplayName = "[APIL-127] a complete body and one that cannot be read have no entry")]
    [InlineData("""{"name":"a","size":1,"lines":[]}""")]
    [InlineData("not json")]
    [InlineData("""{"name":"\ud800"}""")]
    public async Task Nothing_is_found(string body)
    {
        Assert.Empty(await RequiredBody.FindAllAsync(Request(body), Shape, false));
        Assert.Null(await RequiredBody.FindAsync(Request(body), Shape, false));
    }

    [Fact(DisplayName = "[SEC][APIL-127] a hostile body gives one entry more than the cap, told as truncated")]
    public async Task The_list_is_bounded()
    {
        var lines = string.Join(",", Enumerable.Repeat("{}", 500));

        var found = await RequiredBody.FindAllAsync(
            Request("{\"name\":\"a\",\"size\":1,\"lines\":[" + lines + "]}"), Shape, false);

        Assert.Equal(ValidationErrorSink.Cap + 1, found.Count);
        using var answer = JsonDocument.Parse(RequiredBody.ListBody(found)!);
        Assert.Equal(ValidationErrorSink.Cap, answer.RootElement.GetProperty("errors").GetArrayLength());
        Assert.True(answer.RootElement.GetProperty("truncated").GetBoolean());
    }

    [Fact(DisplayName = "[APIL-127] a field a rule reported keeps the rule's entry, the others follow the rules")]
    public void A_reported_field_keeps_the_rule()
    {
        var sink = new ValidationErrorSink();
        sink.Add("name", "required", "Name is required");

        RequiredBody.AddTo(
            sink,
            [
                new ValidationError("name", "required", "name is required"),
                new ValidationError("size", "required", "size is required"),
            ]);

        Assert.Equal(
            [
                new ValidationError("name", "required", "Name is required"),
                new ValidationError("size", "required", "size is required"),
            ],
            sink.Errors);
    }

    [Fact(DisplayName = "[APIL-127] the answer for missing members alone has the list shape, and none for none")]
    public void The_list_answer()
    {
        Assert.Null(RequiredBody.ListBody([]));
        Assert.Equal(
            """{"error":"size is required","errors":[{"field":"size","code":"required","message":"size is required"}]}""",
            RequiredBody.ListBody([new ValidationError("size", "required", "size is required")]));
    }
}
