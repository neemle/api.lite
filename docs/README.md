# Neemle.ApiLite documentation

| Page | What it covers |
| --- | --- |
| [Concepts](concepts.md) | what the generators read, what they write, the models, gates and audits a host declares, and the host contract the generated code calls |
| [Migrating to model declarations](migration-model-declaration.md) | the change from the former access surface: the steps, old symbol to new declaration, two worked hosts, and what has no effect after the change |
| [Build properties](build-properties.md) | every `ApiLite*` property, its default and when to set it |
| [Pre-compile mode](precompile.md) | running the generators before the compiler with the packaged runner |
| [Diagnostics](diagnostics.md) | every `APILITE###` diagnostic the generators report |
| [MCP events](mcp-events.md) | the Events extension: event types, the source, poll, push and webhook delivery, what the application owns and the limits |
| [Authentication](authentication.md) | providers, the two surfaces and the chain, personal access tokens, ASP.NET delegation, per-action schemes, what the host owns |
| [Dynamic fields](dynamic-fields.md) | fields defined at run time: the `[McpConfiguredMap]` container, what is generated for it, the application's seam and the limits |
| [JSON](json.md) | how request bodies, `Outcome<T>` values and MCP envelopes are read and written, the codec roots and the `ApiLiteJson` switch |
| [Peer generators](peer-generators.md) | what a generator that adds members to a body type must do for the ApiLite generators to see them, and the APILITE031 warning when it does not |
| [Development manual](development-manual.md) | build, test and mutate with `docker/test/run.sh`; layout; the package |
| [Installation manual](installation-manual.md) | package, feeds, `nuget-local`, the two generator modes, checking |
| [Configuration manual](configuration-manual.md) | every setting and default; MCP, OpenAPI, JSON paths; versioning |
| [Testing](testing.md) | the test stages, `docker/test/run.sh`, where results go and the stages that do not apply |

The [demo](../demo/README.md) is a runnable service that uses the package the way these pages describe.
