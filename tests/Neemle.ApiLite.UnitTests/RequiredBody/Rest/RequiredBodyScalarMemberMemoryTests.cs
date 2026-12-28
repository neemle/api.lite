// Section 803 provenance: APIL-72, FULL, round 1.
using System.Text;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RequiredBodyScalarMemberMemoryTests
{
    private const int Count = 20_000;
    private const int Warmups = 3;
    private const int Attempts = 5;
    private const long Ceiling = 256L * Count;

    [Fact(DisplayName =
        "[APIL-72 F-72-1] valid scalar members do not allocate field paths")]
    public async Task Valid_scalar_members_do_not_allocate_field_paths()
    {
        var name = new string('p', 512);

        var prefix =
            "[{\"" + name + "\":[3,1]},[2,2],";

        var controlShape =
            prefix + "{\"x\":[3,-1]}]";

        var examinedShape =
            prefix + "{\"x\":[3,-1],\"y\":[3,-1]}]";

        var elements = string.Join(
            ",",
            Enumerable.Repeat(
                """{"x":"ok","y":"ok"}""",
                Count));

        var body = Encoding.UTF8.GetBytes(
            "{\"" + name + "\":[" + elements + "]}");

        for (var i = 0; i < Warmups; i++)
        {
            await Measure(body, controlShape);
            await Measure(body, examinedShape);
        }

        var control = long.MaxValue;
        var examined = long.MaxValue;

        for (var i = 0; i < Attempts; i++)
        {
            control = Math.Min(
                control,
                await Measure(body, controlShape));

            examined = Math.Min(
                examined,
                await Measure(body, examinedShape));
        }

        var additional = examined - control;

        Assert.True(
            additional < Ceiling,
            $"The additional valid scalar member allocated " +
            $"{additional:N0} bytes across {Count:N0} objects.");
    }

    private static async Task<long> Measure(
        byte[] body,
        string shape)
    {
        var context = new DefaultHttpContext();

        context.Request.ContentType = "application/json";
        context.Request.Body = new MemoryStream(body);

        var before = GC.GetAllocatedBytesForCurrentThread();

        var search = RequiredBody.FindAsync(
            context.Request,
            shape,
            false);

        var allocated =
            GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(search.IsCompletedSuccessfully);
        Assert.Null(await search);

        return allocated;
    }
}
