# Authentication

The library does credential verification only: it asks providers who the caller of a request is and hands the answer to
the generated code. It issues no token, keeps no user store and decides nothing about what a caller may do beyond what
the attributes of an action declare. The `Neemle.ApiLite` package pulls in no third-party package for authentication.
Client or protocol packages for SAML or OpenID Connect are separate and out of scope: the host registers its own
ASP.NET handlers.

## Providers

A provider implements `IAuthenticationProvider`:

| Member | What it is |
| --- | --- |
| `Name` | letters, digits, `.`, `_` and `-`; unique on its surface; the name of its OpenAPI security scheme |
| `Descriptor` | an `AuthSchemeDescriptor`: the name and the security scheme object published for it |
| `AuthenticateAsync(context, cancellationToken)` | one of `AuthResult.Anonymous()`, `Authenticated(principal)`, `Challenge(challenge)` or `Failed()` |

The principal of an authenticated result names the provider that made it: `AuthPrincipal.Scheme` is the provider's
`Name`.

The principal's subject is the user id on both surfaces, and the providers of a host share one namespace of user ids: no
provider name is added to a subject, and `IAuthorizer.HasPermissionAsync(userId, permission)` is not told which provider
answered. Two providers that answer the same subject for different people give them one identity. Keeping the subjects
apart is the application's job: in its PAT lookup, in the claim it names as `SubjectClaim`, or in a provider of its own.

Every value of a scheme descriptor and of its resource metadata (URLs with their query, scope names and descriptions,
bearer format, parameter names) is published verbatim in served documents, so put no secret into any of them. URLs with
userinfo or a fragment are refused; a query is not inspected. Flow, refresh and `openIdConnect` URLs are absolute `http`
or `https` URLs (a relative URL is refused). Authorization servers are `https`, or `http` on a loopback host, without a
query.

## Two surfaces, configured apart

REST and MCP authentication are configured independently, each with its own ordered list:

| Call | Effect |
| --- | --- |
| `options.Auth.Use(provider)` | adds the provider to both surfaces |
| `options.Auth.Rest.Use(provider)`, `options.Auth.Mcp.Use(provider)` | adds it to one |
| `...UseRegisteredAuthenticator()` | adds the host's registered `IAuthenticator` to that surface as the provider `bearer` |
| `...None()` | the surface takes no provider; start-up refuses a protected action or tool on it |
| `options.Auth.Mcp.Use(provider, p => p.AsResourceServer())` | marks an MCP resource server (MCP only) |
| `options.Auth.ProviderTimeout` | the time one provider has for one request; default 5 seconds; greater than 0 and at most 4,294,967,294 ms, otherwise start-up refuses |

`ProviderTimeout` bounds which result is accepted: one that arrives at or after it is refused with `401`. It does not
interrupt a provider that blocks its thread (the request is held until the provider returns) and does not stop work
that ignores the cancellation token. This holds for every provider; [the default scheme](#aspnet-delegation-jwt-openid-connect-oauth-saml)
is the one case where a late success is accepted.

While no surface is configured at all, a registered `IAuthenticator` serves both, and the legacy `IAuthenticator`
behaviour is unchanged, with no new header. REST asks it only where a caller is needed. MCP asks it on every `POST` and
answers `401` to a call without a caller, public tools included. As soon as one surface is
configured (`Use`, `UseRegisteredAuthenticator` or `None`), a configured surface never inherits the legacy
`IAuthenticator` from the other, and the other surface does not inherit it either: name it with
`UseRegisteredAuthenticator()` where it is wanted.

The `bearer` provider of `UseRegisteredAuthenticator()` answers `Failed`, never `Anonymous`, when there is no user, so a
provider listed after it is not asked for such a caller.

## The chain

The providers of a surface are asked in list order, on every request of a generated REST endpoint (public ones
included) and on every MCP `POST`:

- `Anonymous` passes on to the next provider.
- `Authenticated`, `Challenge` and `Failed` are terminal: a credential one provider rejected is not offered to another.
- A provider that throws or times out is `Failed`, and so is a `null` answer: the caller gets `401`.
- Several credentials in one request resolve by list order.

When every provider passes, the caller is anonymous: a protected action answers `401`, and on MCP the public tools are
served.

## 401, 403 and challenges

A refused caller gets `401 {"error":"Unauthorized"}`; a caller without a permission gets `403`, or on MCP a tool error.
A `WWW-Authenticate` header is sent when a provider answers `Challenge`, or for a provider that is `oauth2` or
`openIdConnect` or has `ResourceMetadata`; on MCP it names the protected-resource metadata. The endpoint-level
`403 insufficient_scope` challenge is not built: tool errors carry scope refusals. See
[protected-resource metadata](installation-manual.md#protected-resource-metadata-of-the-mcp-surface).

The library checks no token audience. That is the job of the application's provider.

A protected MCP tool needs a subject that is a GUID; what each surface answers for another subject is in
[concepts](concepts.md#security-and-admission-rest-and-mcp).

## Restricting an action to some providers

`[Authorize(Scheme = "a,b")]` allows only the named providers to authenticate the caller of an action or of its MCP
tool. The list is split on `,`; nothing is trimmed or case-folded. A method's `Scheme` replaces its class's; an
attribute without one keeps the class's.

- REST asks only the listed providers, challenges with theirs and refuses a principal that names another provider.
- MCP has one principal per `POST`, chosen over all MCP providers. A tool that does not list its scheme is left out of
  `tools/list`, and a call of it is answered `Unauthorized`. A credential that two providers accept is judged by the
  first.
- `MapApiLite()` refuses to start when a listed name is not registered on either surface, or a surface the action is on
  has none of them. A host with no `options.Auth` configuration accepts `bearer` only.
- A list the build can see is wrong is `APILITE067` or `APILITE051` on a REST action ([diagnostics](diagnostics.md)).
- The restriction is read by `MapApiLite()` and the generated `McpHost`. A host that maps the generated endpoints itself,
  or serves tools through a dispatcher of its own, applies no restriction.

## Personal access tokens

`PatAuthenticationProvider` takes a lookup delegate, `Func<string, CancellationToken, ValueTask<PatIdentity?>>`, and
`PatOptions`:

| Option | Default | Meaning |
| --- | --- | --- |
| `Name` | `pat` | the provider's name |
| `HeaderName` | none | the header that carries the token; none means `Authorization: Bearer` |
| `Prefix` | none | only a value that starts with it is this provider's |
| `AllowQueryToken` | `false` | also read the query parameter `access_token`; off by default |
| `MaxTokenLength` | 256 | a longer token is refused |

A token takes ASCII letters, digits and `. _ ~ + / = -`. Another character, or a token longer than the limit, is `401`
without a lookup. The lookup answers a `PatIdentity` (subject, token id, scopes, expiry) or `null`; `null`, an expired
identity, a token id equal to the token and a delegate that throws are `401`.

A PAT that shares the `Authorization: Bearer` carrier with another bearer provider needs a prefix or a distinct carrier:
without one, the PAT provider claims every bearer token that reaches it.

With `AllowQueryToken`:

- the header carrier keeps working; a token in both carriers, or a repeated parameter, is `401`;
- the published scheme becomes `apiKey` in the query, and the header carrier is then not declared;
- a PAT in a query string can reach infrastructure logs outside the library's control; the library sets no
  `Cache-Control: private` and does not strip the parameter;
- keep it off on `Auth.Mcp`: MCP authorization forbids tokens in the query;
- with a prefix, a PAT provider listed first accepts a prefixed query token although the header holds another
  provider's token, and that provider is not asked;
- a JWT handler that also reads `access_token` collides with a query PAT provider with no prefix listed before it.

The lookup delegate:

- receives the raw token and must return only values that are not secret;
- may run concurrently;
- must honour cancellation: a delegate that blocks and ignores the token holds the request until it returns, and the
  result is then refused.

**What the host application owns.** Two duties are the application's, not the library's:

1. Protection against token guessing and lookup load, by rate limiting and lockout. The library has neither and calls
   the lookup delegate for every wrong token it passes on, also on public REST actions and on MCP `POST`s before the
   Origin check.
2. Constant-time comparison of the token inside the lookup delegate (or a lookup by a hash of the token). The provider
   holds no stored token and adds no timing branch over one beyond the delegate. Its checks of the presented token
   (prefix, length, characters) depend on what was sent. Neither is a tested property.

## The PAT in an action

`[CurrentPat] McpCaller caller` hands an MCP tool the caller and its principal. A parameter of a host class or interface
`TPat` is filled by the application's `IPatMapper<TPat>` when the principal's kind is PAT. With no PAT principal or no
mapping a nullable parameter is `null` and a non-nullable one answers `Unauthorized` without running; `MapApiLite()`
refuses to start when a non-nullable one has no registered mapper.

On REST, `[CurrentPat]` binds `null` as before (a non-nullable parameter is `APILITE016`). The real PAT is bound on MCP
only.

## ASP.NET delegation: JWT, OpenID Connect, OAuth, SAML

`AspNetAuthenticationProvider(schemeName, descriptor, options)` asks an ASP.NET authentication scheme the host
registered and maps the principal its handler authenticated. Signature, expiry, issuer and audience validation, and
every protocol rule, are the host handler's. An interactive handler (OpenID Connect code flow, SAML) authenticates a
session credential. What was verified here is the delegation only, with test handlers.

| Option | Meaning |
| --- | --- |
| `SubjectClaim` | the claim that holds the subject; by default the name identifier, then `sub` |
| `Claims` | the claim types copied into the principal; `aud` is always copied |

No result is `Anonymous`; a failed or unauthenticated result, a principal without a subject and an unreadable scope or
audience claim are `401`. A scheme that is not registered is refused at start-up.

**The default scheme.** When the authentication middleware is in the pipeline and the delegated scheme is the default
authenticate scheme (named as the default, or the only registered scheme while the automatic default is on), or one of
the two forwards to the other, directly or through a chain of forwards, or both forward to a third scheme, ASP.NET runs
the handler before the library: `ProviderTimeout` does not bound that run, a late success is accepted, and a throwing
handler ends the request with the host's error handling (500 by default), not `401`. To avoid it, do not make the
delegated scheme the default, and let no forwarding, direct or chained, lead the two to the same handler.

**What the host application owns.** Protection against token guessing and lookup load (rate limiting and lockout) is the
host application's duty for delegated schemes too: the library has neither and asks the handler for the requests it
passes on.

**Cross-site request forgery.** A handler that reads a credential the browser sends by itself, a cookie for one, lets
another site make requests in the user's name. Protection against that is the host application's duty, on REST and on
MCP: the library adds no antiforgery check and does not warn about such a scheme. REST checks no `Origin` header; an
action with a body parameter refuses a request that is not declared as JSON (`400`), and an action without one has no
such guard. The MCP endpoint that `MapApiLite()` maps refuses a request whose `Origin` header is neither its own origin
nor listed in `McpOptions.AllowedOrigins` (`403`).

## OpenAPI

The served document declares one security scheme for each REST provider, and each authenticated operation lists them as
alternatives; a restricted operation lists only its providers. `OpenApiDocument.Compose` writes the schemes it is given,
and throws for a restricted operation that names a scheme it was not given ([configuration manual](configuration-manual.md#openapi)).

Three limits apply to a document you compose yourself:

- `OpenApiDocument.Compose` with no scheme writes `"security": []` on a protected operation, which OpenAPI reads as no
  security, while the operation still lists `401`. Pass it the schemes of your REST providers. A restricted operation
  throws instead.
- The generated `<Assembly>OpenApi.Paths` hold a marker, `[{"@apilite.rest":[]}]` (`[{"@apilite.rest:r,m":[]}]` for an
  action restricted to `r,m`), not scheme names. `MapApiLite()` and `Compose` replace it; an application that puts the
  raw paths into a document itself publishes the marker.
- A module built by an older generator holds the literal requirement `bearer`, which nothing replaces. `MapApiLite()`
  refuses to start unless a REST provider is named `bearer`; `Compose` writes it as it is, whatever schemes it was given.

## Not verified

The real NativeAOT publish of an application that uses these providers was not verified.
