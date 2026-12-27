using System.Threading.Tasks;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection(nameof(SweepHost))]
public sealed class SweepHostCacheTests(SweepHost sweep)
{
    [Fact]
    public async Task Different_json_modes_use_distinct_hosts()
    {
        var jsonLite = await sweep.Models(
            SweepRest.Source,
            "jsonlite");

        var stj = await sweep.Models(
            SweepRest.Source,
            "stj");

        Assert.NotSame(jsonLite, stj);
    }
}
