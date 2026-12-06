// Reviewer-authored attack test, admitted unchanged. Provenance: item APIL-52, pass FULL, round 1.
using Xunit;

namespace Neemle.ApiLite.Tests;

// Allocation accounting is process-wide; exclude other xUnit collections.
[CollectionDefinition("APILITE031 full attacks", DisableParallelization = true)]
public sealed class PeerAnalyzerFullAttackCollection
{
}
