using Microsoft.AspNetCore.Http.Features;

namespace Neemle.ApiLite.Tests;

internal sealed class PushResponse : HttpResponseFeature
{
    internal bool Started { get; set; }

    public override bool HasStarted => Started;
}
