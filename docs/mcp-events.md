# MCP events

The Events extension `io.modelcontextprotocol/events` (`McpEventsExtension.Id`) lets a client learn of things that
happen in the application: it lists event types and reads their occurrences by poll, by a push stream or by webhook. The
extension is Beta, and it belongs to the modern era only (see [Concepts](concepts.md#mcp-eras-discovery-runtime-tools-and-notifications)).
The settings named here are in the [configuration manual](configuration-manual.md#mcp-options).

## Turning events on

Events are off by default. A host sets `McpOptions.Events` and the delivery modes it offers in
`McpOptions.EventDelivery` (`Poll` by default; any non-empty set of `Poll`, `Push` and `Webhook`). With events off, on a
legacy-only host and on the legacy era, every `events/*` method is an unknown method (`-32601`). While events are on,
`server/discover` declares the extension under `capabilities.extensions`.

## Event types

An event type has a name, a description, the delivery modes it offers, a JSON schema of its arguments and of its
payload, and the access it requires. A type without access is refused; there is no open default.

A host that serves MCP through a `[McpToolHost]` declares a type on the record of its payload. It is registered when the
MCP path is mapped, with events on; one refused type leaves none registered and stops the start. With events on, the MCP
host is constructed once at start-up, to read the types it declares. From
`EventAttributeHttpTests`:

```csharp
[McpToolHost]
public partial class Host : McpHost;

[McpEvent("alert.raised")]
[RequirePermission("alerts.read")]
public sealed record AlertRaised(string Text);
```

`[McpEvent]` takes `Description`, `Delivery` (left unset, the modes the host enabled) and `Arguments` (the record of a
subscription's arguments; left unset, an object with no member). The access of the type is its `[Authorize]` or
`[RequirePermission]`; a permission needs a registered `IAuthorizer`. The build reports `APILITE052`, `APILITE053` and
`APILITE068` ([diagnostics](diagnostics.md)). An `[Authorize]` that carries an argument, such as
`[Authorize(Scheme = ...)]`, counts as no access, even with a `[RequirePermission]` beside it: the build reports
`APILITE053` and start-up refuses the type.

A host adds and removes types at run time through `IMcpEventTypeRegistry` (`Add`, `Remove`, `Apply`); a change is all or
none. An `McpEventType` carries a `McpToolSecurity`: an access and an optional gate of the application.

`events/list` shows a caller only the types it may use. As with tools, a type with a gate is listed to any signed-in
caller: the gate is asked when the type is used.

## The event source

`IMcpEventSource` is where occurrences live: the application publishes into it, the library reads from it. The source
decides what arguments, cursor and age it takes, and refuses one with `McpEventRefusedException`. The library does not
check arguments against the input schema and passes event data through unchanged.

The occurrences of one event type follow each other in the order they were published, and their timestamps do not
decrease in cursor order. A webhook replay relies on it: its age limit ends when its position first moves.

The default `InMemoryMcpEventSource` keeps a ring of `McpOptions.EventRingCapacity` occurrences per event type. It is for
one instance: it is not durable, it does not remove a repeated `eventId`, and several instances need a source of the
host's own. A cursor names the event type and a position and is authenticated with `McpOptions.EventCursorKey` (empty: a
random key per source). A shared key does not share rings: a cursor of another instance or an earlier run is refused or
reported truncated, never resumed. When the clock reads earlier than it did for the occurrence before of the same event
type, the built-in source gives the new occurrence that one's time.

## Poll and push

`events/poll` takes `name`, `arguments`, `cursor` (null: from now), `maxAgeMs` and `maxEvents`, and answers `events`,
`cursor`, `truncated`, `hasMore` and `nextPollMs`. The library keeps no state per client for it.

`events/stream` answers one server-sent event stream: `notifications/events/active`, then `event`, `heartbeat`, `error`
and, when the subscription ends, `terminated`. It reads the source every `McpOptions.EventStreamReadMs` and sends a
heartbeat when quiet for the granted interval (`heartbeatMs`, held between `McpOptions.EventHeartbeatMinMs` and
`McpOptions.EventHeartbeatMaxMs`). The type's gate, the admission stage and the access are asked when the stream is
requested, and again before every `event`, every `heartbeat` and a later `active` (sent when a read reports
`truncated`); a refusal, or a removed or changed type, ends the stream with `terminated`. The `error`, `terminated` and
final-result frames are sent without asking: they carry no event data.

A request that is wrong in `events/poll`, in `events/stream` before the stream opens, or in `subscriptions/listen` is
answered `-32602` with HTTP `400`, as the two webhook methods answer. A refusal of the source at the first read of a
stream is answered so too; a later one ends the stream with `terminated`. `events/poll` and `events/stream` carry
`Mcp-Name` equal to the event name.

A client that listens with `subscriptions/listen` and `eventsListChanged: true` receives
`notifications/events/list_changed` when the set of types changes.

## Webhook delivery

### Subscribing

`events/subscribe` takes `name`, `arguments`, `delivery: {mode: "webhook", url, secret}`, `cursor`, `maxAgeMs` and
`ttlMs`, and answers `id`, `refreshBefore`, `cursor` and `truncated`. The request needs a signed-in caller (`-32024`
otherwise; a blank or all-zero user id names nobody) and `Mcp-Name` equal to the event name.

- `url` is an absolute `https` URL.
- `secret` is made by the client: `whsec_` and the base64 of 24 to 64 bytes. It is never echoed; the store holds it, and
  a store guards it as a credential.
- Params that cannot be taken answer HTTP `400` with `-32602`; a `ttlMs` of 0 or less is one of them.
- A type without webhook delivery answers `-32026`.

The `id` is derived from the caller's user id, the URL, the event name (in any casing) and the canonical arguments.
Subscribing again with the same four is a refresh: the same `id`, a new end, the secret replaced, and
the position taken from `cursor` (null or absent: from now).

A new subscription is stored only after the endpoint is verified: the library POSTs
`{"type":"verification","challenge":...}`, signed, and the endpoint answers a `2xx` whose JSON body holds the same
`challenge` within 4096 bytes. Otherwise the answer is `-32027` with `data.reason` `challenge_failed`,
`connection_refused`, `timeout` or `tls_error`, and nothing is stored. A refresh is not verified again.

The grant is `ttlMs`, or `McpOptions.WebhookTtlMs`, held between `McpOptions.WebhookTtlMinMs` and
`McpOptions.WebhookTtlMaxMs`. `ttlMs: null` is granted no expiry only by a durable store; otherwise it is granted the
most.

`events/unsubscribe` takes `name`, `arguments` and `delivery: {url}`. Only the caller who subscribed finds the
subscription; anyone else is answered `-32023` with `data.kind` `subscription`, as for an unknown one.

### The store

`IMcpWebhookStore` holds the subscriptions. The default is in memory and not durable: a restart forgets them, and each
instance has its own. Several instances, and subscriptions without expiry, need a store of the host's own, which also
grants the claim (`TryClaimAsync`) that lets one instance deliver a subscription at a time.
A host's store keeps every member of a subscription, `MaxAgeMs`, `MaxAgeAskedAt` and `Revision` included: the age limit
of a later read is worked out from the first two, and `Revision` is new at each subscribe and refresh.
`SaveCursorAsync` moves a position only from the one expected, and clears `MaxAgeMs`. `RemoveRevisionAsync` removes a
subscription only while its `Revision` is unchanged. Each is one atomic step.

### Delivering

A host that offers webhook events runs a background worker. Every `McpOptions.WebhookReadMs` it reads each live
subscription from its saved position and POSTs each occurrence as `{eventId, name, timestamp, data, cursor}`.

- A `2xx` ends a message. `410` and `413` are not retried. Anything else, a redirect included, is retried with the same
  `webhook-id` and a fresh timestamp and signature, up to `McpOptions.WebhookMaxAttempts`. The wait before a retry
  grows exponentially: `McpOptions.WebhookRetryBaseMs`, doubled for each retry after the first, at most 20 times, plus a
  random part under the base (jitter), capped at `2147483647` ms.
- Delivery is a bounded number of attempts, not a guarantee. After the final unsuccessful attempt the worker stops
  retrying that message and advances the subscription cursor. An occurrence can also arrive more than once. The
  `webhook-id` is the same only within one delivery: a later pass sends the occurrence with a new one, so a receiver
  removes repeats by `eventId`.
- Before each message the type's gate and access are asked for the stored caller, in a scope of its own. The admission
  stage is not asked: there is no request. A refusal, a removed type, a changed schema or a type that no longer offers
  webhook sends `{"type":"terminated","error":{...}}` and removes the subscription. A gate or authorizer that throws
  counts as a refusal.
- A read that lost occurrences sends `{"type":"gap","cursor":...}` first.
- Before every attempt the subscription is read again, in a scope of its own: removed or expired gets nothing more.
  Stopping the host, and unsubscribing on the instance that delivers, cancel the attempt in flight; an unsubscribe on
  another instance is seen before the next attempt.
- A subscription's `maxAgeMs` limits what is replayed from the position asked for. Until that position first moves, the
  limit grows by the time since it was asked, up to `McpOptions.EventMaxAgeMsBound`.

### Signing

Each request carries `webhook-id`, `webhook-timestamp`, `webhook-signature` and `X-MCP-Subscription-Id`. The signature
is `v1,` and the base64 of HMAC-SHA256, keyed with the decoded secret, over `<webhook-id>.<webhook-timestamp>.<body>`,
where the body is the exact bytes received. `X-MCP-Subscription-Id` is not covered by the signature: a receiver routes
by the signed body. Event data is untrusted input to the receiver.

### What is the application's

The library does no address checking and sets no load limit. Callback address protection and load limits (request
rates, subscription quotas, concurrent deliveries, backlog) are the application's.

With the default client, any signed-in caller can make the server POST to any https URL, internal addresses included,
and the error reason tells that caller whether it connected.

`IMcpWebhookClient` is the only way the library contacts a callback URL, at subscribe and at every delivery, so it is the
place to check addresses. Covering DNS rebinding needs a check at connect time, in a client of the application's own.
The protocol's duty to validate callback URLs rests on the application. A host replaces the default
`McpWebhookHttpClient` or wraps it, registering its own `IMcpWebhookClient`. From `WebhookHandshakeTests`:

```csharp
private sealed class RefusingWrapper(IMcpWebhookClient inner, Uri refused) : IMcpWebhookClient
{
    public Task<McpWebhookResponse> SendAsync(
        McpWebhookRequest request, CancellationToken cancellationToken = default) =>
        request.Url == refused
            ? Task.FromResult(new McpWebhookResponse(McpWebhookOutcome.ConnectionRefused))
            : inner.SendAsync(request, cancellationToken);
}
```

The default client uses `https` only, platform certificate trust, no redirects, no cookies and no credentials, sends no
trace context or baggage of the caller's activity, and ends an attempt after `McpOptions.WebhookTimeoutMs`. The connect
timeout is not verified by a test.

## Limits

- The built-in source's cursor carries the ring position in clear: it is authenticated, not encrypted. One position
  counter serves a whole event type, so a caller admitted for one set of arguments can tell from two cursors how many
  occurrences were published for all argument sets in between.
- A cursor is bound to the event type, not to the arguments. A caller that holds a cursor taken under one set of
  arguments and is later admitted for another can read the retained occurrences of the second set back to that time.
- The ring and `truncated` are per event type: publications for other argument sets can evict a reader's unread
  occurrences.
- Ring memory per type is the capacity times the payload bound (about 16 MiB by default) plus the argument keys (up to
  about 98 KB each, about 24 MiB per type); the number of types is not capped.
- An `events/poll` answer is held about three times in memory while it is built. The request rate is the application's to
  limit.
- On `events/stream` the admission stage is asked before every event and heartbeat, so a stage that counts requests is
  charged once per frame.
- There is no per-caller cap on streams: one caller can hold every stream slot (`McpOptions.MaxStreams`).
- An `events/stream` read of the source that ignores its cancellation token is not awaited when the stream ends: it keeps
  running after its stream slot is freed, so more than `McpOptions.MaxStreams` reads can run at once. A source of the
  host's own should honour the token.
- A revoked credential takes effect at the next request. That is every later incoming request. Webhook delivery makes
  none: it goes on until the application's authorization (the type's gate, the access asked of `IAuthorizer`) refuses
  the stored caller. An application that revokes a caller's access and wants delivery to stop at once removes that
  caller's subscriptions itself, through `IMcpWebhookStore`: of `ListActiveAsync`, each whose `Caller.UserId` is the
  revoked one, with `RemoveAsync`. Nothing more is attempted for a removed subscription; an attempt already in flight is
  not cancelled, and no `terminated` message is sent.
- A webhook refresh made while a message is being delivered keeps its own position only when it changes the cursor: the
  worker moves a position only from the one it read, in one step in the store, so a refresh that stores the same cursor
  does not stop a running delivery from advancing it. A refresh stores the cursor it sends; when it sends none, or its
  read of the source answers no occurrence, it stores the cursor that read answers. A retry already waiting is sent with
  the refreshed secret, and a subscription refreshed while it is being ended stays.
- A read of the source that is in progress delays the next `heartbeat` of `events/stream` until it returns. The
  server-sent events keep-alive is not affected.
- A claim has no renewal in the port: a lease that lapses during delivery can give a duplicate.
- A saved cursor that the source refuses (a durable store over the in-memory source after a restart) stops that
  subscription's delivery; nothing is reported.
- A system clock set forward while `events/stream` replays with `maxAgeMs` can age out an occurrence that was young
  enough when the stream opened; `truncated` reports it.
- Secret rotation with two signatures, `deliveryStatus` and endpoint suspension are not implemented.
