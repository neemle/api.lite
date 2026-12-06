using System.Collections.Immutable;

namespace Neemle.ApiLite.Generator;

// What the build says about the schema of an [McpEnvelope], besides the envelope itself: the prose of a configured map
// and the ignore attributes the codec is configured with (JsonLiteIgnoreAttributes and the defaults, in the order the
// codec reads them), so the schema leaves out what the codec leaves out.
internal sealed record McpSchemaSettings(string MapProse, ImmutableArray<string> IgnoreNames);
