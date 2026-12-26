# Configuration Reference

How the `Canton.Ledger.*` clients are configured: the canonical configuration sections, every bindable option with its default, how authentication registration is resolved, where to hook `PostConfigure`, and how to register the health checks.

All registration paths validate options eagerly at host startup (`ValidateDataAnnotations()` + `ValidateOnStart()`), so a misconfigured client fails when the host starts, not at the first call.

## Canonical configuration sections

`AddCantonLedger(configuration)` — the recommended one-call registration — reads two sections by convention from the root configuration:

| Section | Binds | Consumed by |
|---|---|---|
| `Canton:Ledger` | `LedgerClientOptions` | `LedgerClient` / `AdminClient` (`Canton.Ledger.Grpc.Client`) |
| `Canton:Auth` | `ClientCredentialsOptions` | `ClientCredentialsProvider` (`Canton.Ledger.Kernel`) |

The per-client overloads (`AddLedgerClient`, `AddAdminClient`, `AddPqsClient`, `AddRestLedgerClient`, `AddCantonAuth`) accept any `IConfiguration` section; their XML docs suggest these conventional names:

| Section | Binds | Registration |
|---|---|---|
| `Canton:Ledger` | `LedgerClientOptions` | `AddLedgerClient(config.GetSection("Canton:Ledger"))` |
| `Canton:Auth` | `ClientCredentialsOptions` | `AddCantonAuth(config.GetSection("Canton:Auth"))` |
| `Canton:Pqs` | `PqsClientOptions` | `AddPqsClient(config.GetSection("Canton:Pqs"))` |
| `Canton:Rest` | `RestLedgerClientOptions` | `AddRestLedgerClient(config.GetSection("Canton:Rest"))` |

A fully configured `appsettings.json`:

```json
{
  "Canton": {
    "Ledger": {
      "GrpcAddress": "https://participant.example.com:5001",
      "UserId": "my-app",
      "Timeout": "00:00:30",
      "Retry": { "Enabled": true }
    },
    "Auth": {
      "Domain": "my-tenant.eu.auth0.com",
      "ClientId": "my-client-id",
      "ClientSecret": "my-client-secret",
      "Audience": "https://daml.com/jwt/aud/participant/<participant-id>",
      "Tls": {
        "ClientCertificatePkcs12Path": "/run/secrets/auth-client.p12",
        "ClientCertificatePkcs12Password": "change-me",
        "CertificateAuthorityBundlePemPath": "/run/secrets/auth-ca.pem"
      }
    },
    "Pqs": {
      "ConnectionString": "Host=localhost;Database=pqs;Username=pqs;Password=pqs"
    }
  }
}
```

### Environment variables

Standard .NET configuration binding applies: replace `:` with `__` (double underscore).

```bash
export Canton__Ledger__GrpcAddress="https://participant.example.com:5001"
export Canton__Auth__ClientId="my-client-id"
export Canton__Auth__ClientSecret="my-client-secret"
```

`TimeSpan` values bind from the invariant format, e.g. `00:00:30` for 30 seconds.

## `LedgerClientOptions` (`Canton:Ledger`)

| Key | Type | Default | Notes |
|---|---|---|---|
| `GrpcAddress` | `string` | — (required) | gRPC endpoint, e.g. `https://localhost:5001`. An `http` address opens a cleartext channel — bearer tokens are then sent readable on the wire and the client logs a warning at construction. Configured `Tls` requires `https`; validation rejects TLS material that a plaintext channel would ignore. |
| `UserId` | `string?` | `null` | User id for command submissions. |
| `MaxMessageSize` | `int` | `104857600` (100 MB) | Maximum gRPC message size in bytes. |
| `KeepAlivePingDelay` | `TimeSpan` | `00:01:00` | Interval between HTTP/2 keep-alive pings, so a silently dropped connection fails a long-running stream promptly. At least `00:00:01`, or `-00:00:00.001` (`Timeout.InfiniteTimeSpan`) to send no pings; anything else fails startup validation. |
| `KeepAlivePingTimeout` | `TimeSpan` | `00:00:20` | How long a ping waits for its acknowledgement before the connection counts as dead. At least `00:00:01`, or `-00:00:00.001` (`Timeout.InfiniteTimeSpan`) to wait without limit; anything else fails startup validation. |
| `Timeout` | `TimeSpan?` | `00:00:30` | Per-attempt gRPC deadline. With retries enabled each attempt gets a fresh budget; the caller's `CancellationToken` is the overall ceiling. `null` means no SDK-side deadline. Must be positive when set. |
| `Retry:Enabled` | `bool` | `false` | Opt-in retry pipeline for unary RPCs. Only transient transport failures (`Unavailable`, `DeadlineExceeded`) are retried. |
| `Retry:MaxRetryAttempts` | `int` | `3` | Maximum retry attempts once enabled. `0` sends each call once. Must be ≥ 0. |
| `Retry:Delay` | `TimeSpan` | `00:00:00.200` | Base delay between attempts (exponential backoff). Must be between `00:00:00` and one day. |
| `Retry:MaxDelay` | `TimeSpan` | `00:00:30` | Longest single wait between attempts: the exponential backoff stops growing here. Must be at least `Retry:Delay` and at most one day. |
| `Tls:ClientCertificatePemPath` | `string?` | `null` | Path to the PEM file holding the client certificate and any intermediates. Doubles as the key file when `ClientCertificateKeyPemPath` is unset or blank. One client-identity source at most: this, `ClientCertificatePkcs12Path`, or a code-only `ClientCertificate`. |
| `Tls:ClientCertificateKeyPemPath` | `string?` | `null` | Path to the client certificate's private key when it lives in a file of its own. Requires `ClientCertificatePemPath`; an empty or whitespace value selects the combined PEM instead. |
| `Tls:ClientCertificatePkcs12Path` | `string?` | `null` | Path to the PKCS#12 (`.pfx` / `.p12`) file holding the client certificate, its private key and any intermediates. |
| `Tls:ClientCertificatePkcs12Password` | `string?` | `null` | Password protecting `ClientCertificatePkcs12Path`; leave unset for an unprotected file. Requires `ClientCertificatePkcs12Path`. |
| `Tls:ClientCertificate` | `X509Certificate2?` | `null` | **Code-only** — not bindable from configuration. An already-loaded client certificate, which must carry a private key. Stays owned by the caller: it must outlive every client built from these options, and the caller disposes it. |
| `Tls:CertificateAuthorityBundlePemPath` | `string?` | `null` | Path to a PEM bundle of certificate authorities that **replaces** the operating-system trust store for this client rather than adding to it. One authority source at most: this or `CertificateAuthorities`. |
| `Tls:CertificateAuthorities` | `X509Certificate2Collection?` | `null` | **Code-only** — not bindable from configuration. Already-loaded authorities, replacing the OS trust store as above. Rejected at startup when empty — an empty custom trust store rejects every peer. |
| `Tls:RevocationMode` | `X509RevocationMode` | `NoCheck` | How the peer certificate's revocation status is checked: `NoCheck`, `Offline` or `Online`. Undefined numeric values are rejected. It applies on both trust paths: with an authority source, and with the operating-system trust store when none is configured. `Online` fetches the CRL or OCSP response during the TLS handshake, so every new connection needs the authority's revocation endpoint to be reachable; `Offline` reads only what the machine has cached. |
| `Tls:UseOperatingSystemTrust` | `bool` | `false` | States that the peer is validated against the operating-system trust store, which is already what happens with no authority source. It counts as configured TLS and is rejected at startup alongside an authority source. Its use is on the token endpoint's `Tls`, described under authentication. |
| `EmitPartyAndContractSpanTags` | `bool` | `false` | Opt-in: puts the party, contract and user identifiers of a traced call on its span — `canton.submitter.act_as`, `canton.submitter.read_as`, `canton.party_id`, `canton.party_id_hint`, `daml.contract_id`, the `daml.error_metadata.<key>` tags of a rejected command and `canton.user_id` — and keeps the ids in the `Party allocated`, `User created`, `Rights granted` and `Rights revoked` log lines. Off by default, so a tracing backend or log sink never sees who transacted on which contract or whom the participant administers; every other span attribute is emitted either way. |
| `ConfigureChannel` | `Action<GrpcChannelOptions>?` | `null` | **Code-only** — not bindable from configuration. Hook to tune or replace the built `GrpcChannelOptions` (e.g. a caller-owned `HttpMessageHandler`); runs after the SDK's defaults, so what it sets wins. Set it via the delegate overload or `PostConfigure` (below). |

Validation recurses into `Retry` and `Tls`, so a misconfigured retry pipeline or an incoherent set of TLS material also fails at startup.

## `ClientCredentialsOptions` (`Canton:Auth`)

OAuth2 client-credentials token acquisition, with thread-safe TTL caching and automatic refresh.

| Key | Type | Default | Notes |
|---|---|---|---|
| `ClientId` | `string` | — (required) | OAuth2 client identifier. |
| `ClientSecret` | `string` | — (required) | OAuth2 client secret. |
| `Domain` | `string?` | `null` | Identity-provider hostname (`my-tenant.eu.auth0.com`) or absolute http/https URL; `/oauth/token` is appended, preserving any existing path. At least one of `Domain` / `TokenEndpoint` must be set. Values already ending in `/oauth/token`, userinfo, query strings, and fragments are rejected. |
| `TokenEndpoint` | `Uri?` | `null` | Explicit token endpoint; **takes precedence over `Domain`** when both are set. Use for providers that don't follow the `/oauth/token` convention (e.g. Keycloak's `/realms/{realm}/protocol/openid-connect/token`). |
| `Audience` | `string?` | `null` | OAuth2 audience sent with the token request. When set, it must equal the participant's `target-audience` (by default Canton accepts `https://daml.com/jwt/aud/participant/<participant-id>`). Leave it unset only if your identity provider stamps that audience into the token itself. |
| `AllowInsecureTokenEndpoint` | `bool` | `false` | Plaintext `http` token endpoints are rejected at validation time (the token request carries the client secret). Set `true` to opt in, e.g. against localhost during development; a warning is logged whenever a plaintext endpoint is used. This opt-in cannot be combined with configured `Tls`: TLS identity and trust settings require `https`. |
| `SafetyMargin` | `TimeSpan` | `00:00:30` | How far before token expiry a refresh is triggered. Must not be negative. |
| `TokenAcquisitionTimeout` | `TimeSpan` | `00:00:30` | Ceiling on a single token-acquisition HTTP request (token fetches are serialized behind one refresh lock). Must be positive. Governs only token acquisition — `LedgerClientOptions.Timeout` covers the gRPC call. |
| `TokenFailureCooldown:Enabled` | `bool` | `true` | After a failed token fetch, calls fail at once with that failure, without reaching the identity provider, until the cooldown window ends. Set `false` to fetch on every call that finds no cached token. It never re-sends a ledger call or a token request; it only makes calls fail fast for the window after a failed token fetch. |
| `TokenFailureCooldown:InitialDelay` | `TimeSpan` | `00:00:00.500` | Length of the window after the first failure; each further consecutive failure doubles it, and a successful fetch resets it. Each window is shortened by a random amount of up to half its length, so clients that failed together do not all fetch again at once. Must be positive. |
| `TokenFailureCooldown:MaxDelay` | `TimeSpan` | `00:00:30` | Longest the window grows to. Must not be below `InitialDelay`. |
| `Tls:ClientCertificatePemPath` | `string?` | `null` | Path to the PEM file holding the token client's certificate and any intermediates. Doubles as the key file when `ClientCertificateKeyPemPath` is unset or blank. One client-identity source at most: this, `ClientCertificatePkcs12Path`, or a code-only `ClientCertificate`. |
| `Tls:ClientCertificateKeyPemPath` | `string?` | `null` | Path to the token client's private key when it lives in a file of its own. Requires `ClientCertificatePemPath`; an empty or whitespace value selects the combined PEM instead. |
| `Tls:ClientCertificatePkcs12Path` | `string?` | `null` | Path to the PKCS#12 (`.pfx` / `.p12`) file holding the token client's certificate, private key and any intermediates. |
| `Tls:ClientCertificatePkcs12Password` | `string?` | `null` | Password protecting `ClientCertificatePkcs12Path`; leave unset for an unprotected file. Requires `ClientCertificatePkcs12Path`. |
| `Tls:ClientCertificate` | `X509Certificate2?` | `null` | **Code-only** — not bindable from configuration. An already-loaded client certificate, which must carry a private key. Stays owned by the caller and must outlive the token client. |
| `Tls:CertificateAuthorityBundlePemPath` | `string?` | `null` | Path to a PEM bundle of certificate authorities that **replaces** the operating-system trust store for the token client. One authority source at most: this or `CertificateAuthorities`. |
| `Tls:CertificateAuthorities` | `X509Certificate2Collection?` | `null` | **Code-only** — not bindable from configuration. Already-loaded authorities replacing the OS trust store. Rejected at startup when empty. |
| `Tls:RevocationMode` | `X509RevocationMode` | `NoCheck` | How the identity provider certificate's revocation status is checked: `NoCheck`, `Offline` or `Online`. Undefined numeric values are rejected. It applies with an authority source and with the operating-system trust store alike; `Online` fetches the CRL or OCSP response during the TLS handshake. |
| `Tls:UseOperatingSystemTrust` | `bool` | `false` | States that the token endpoint is validated against the operating-system trust store, for an identity provider on a publicly trusted certificate. It changes nothing about the handshake; it counts as configured TLS, so it satisfies the startup check described below when the ledger connection configures `Tls`. Rejected at startup alongside an authority source, which replaces that trust store. |

Authentication TLS is configured independently from ledger transport TLS. When `AddCantonAuth` installs `ClientCredentialsProvider`, configuring `LedgerClientOptions.Tls` or `RestLedgerClientOptions.Tls` without also configuring `ClientCredentialsOptions.Tls` fails at startup; pre-existing static and custom token providers are unaffected. When the ledger sits behind a private certificate authority and the identity provider presents a publicly trusted certificate, set `Tls:UseOperatingSystemTrust` to `true` on the authentication options: the token endpoint keeps the operating-system trust store and the check passes. Configured authentication TLS also requires an effective `https` token endpoint because its identity and trust material cannot apply over plaintext `http`.

## `PqsClientOptions` (`Canton:Pqs`)

| Key | Type | Default | Notes |
|---|---|---|---|
| `ConnectionString` | `string` | — (required) | PostgreSQL connection string for the PQS database. Required even when an `NpgsqlDataSource` is registered (it is still validated at startup); when a data source *is* registered in the container, connections are opened from it instead. |

## `RestLedgerClientOptions` (`Canton:Rest`)

| Key | Type | Default | Notes |
|---|---|---|---|
| `HttpAddress` | `string` | — (required) | JSON Ledger API base address, e.g. `http://localhost:7575`. Configured `Tls` requires `https`; validation rejects TLS material that a plaintext client would ignore. Unconfigured TLS still permits `http` for deliberate local development. |
| `UserId` | `string?` | `null` | User id for command submissions; when omitted the participant derives it from the access token. |
| `StreamWindowLimit` | `long` | `200` | Cap on the entries one window of a looped read returns, sent as the `limit` query parameter on every window the pagination loop opens. Matches the participant's own `http-list-max-elements-limit` default; a participant configured below it answers the first window with `413`. Must be positive. |
| `StreamWindowIdleTimeout` | `TimeSpan` | `00:00:00.250` | How long the participant holds one window open once no further entry arrives, sent as `stream_idle_timeout_ms` on every window of an open-ended read (a read with an end offset sends none) and rounded down to whole milliseconds. A live tail delivers an entry only once its window closes, so this also bounds how far a followed stream trails the ledger; a quiet followed stream costs about four requests a second at the default. Must be at least one millisecond and must be strictly below the `Timeout` of the named `HttpClient` (100 seconds unless you change it; an infinite `Timeout` imposes no limit), which is checked when that client is first created and at startup in a host; raising it past the participant's own request timeout ends the stream instead of holding the window longer. Once a hundred consecutive windows come back neither advancing the offset nor held by the participant, the client waits this long before reopening each further window. |
| `MaxResponseBodyBytes` | `long` | `104857600` (100 MiB) | The most bytes the client reads from one response body, counted as they arrive, so a body with no `Content-Length` or an understated one is stopped at the cap too. Applies to typed calls, to every window or page of a looped read, and to the raw interfaces. A body over the cap is reported as an undecodable body: the commit state is `NotCommitted` for a read, `Committed` for a write whose success implies its effect, and `Unknown` for a submission the participant only accepted; a looped read ends with a terminal in-band `StreamError`. An error response over the cap keeps its HTTP status and drops its body. Matches the gRPC client's `MaxMessageSize`. Must be positive. |
| `EmitPartyAndContractSpanTags` | `bool` | `false` | Opt-in, the counterpart of the gRPC option of the same name: puts `canton.user_id` on admin spans, `daml.contract_id` and the `daml.error_metadata.<key>` tags of a rejected command on command spans, keeps the ids in the `Party allocated`, `User created`, `Rights granted` and `Rights revoked` log lines, and lets a failed admin call's span status carry the server's message. Off by default, so a tracing backend or log sink never sees whom the participant administers or which contract a command exercised, and a failed call's span status carries only the HTTP status code, such as `404`. |
| `Timeout` | `TimeSpan?` | `00:00:30` | Per-attempt deadline for the typed client calls, the same meaning and default as the gRPC option. A per-call `timeout` overrides it; `null` sets no SDK-side deadline and leaves the call bounded by the named `HttpClient`'s own `Timeout`, 100 seconds unless the host changes it. With retries enabled each attempt gets a fresh budget, but the named client's timeout runs across the whole call, retries and backoff included, and ends it when it elapses even if attempts remain: with `Retry:Enabled` and the default `Retry:MaxRetryAttempts`, 30 s × 4 attempts is 120 s and the call ends at 100 s. The worst case for one call is therefore the lesser of `timeout × (1 + Retry:MaxRetryAttempts)` plus backoff and the client's timeout. A call the client's timeout ends is not retried and raises `LedgerOperationException` with `Status` `TransportStatus.NoResponse`; its commit state is `NotCommitted` for a read and `Unknown` for a write. To allow longer calls, raise the client's timeout, `services.AddHttpClient(ServiceCollectionExtensions.HttpClientName).ConfigureHttpClient(client => client.Timeout = TimeSpan.FromMinutes(5))`, where `HttpClientName` is `Canton.Ledger.Rest`; pass a `CancellationToken` for a hard cap on the whole call. Must be positive when set. Open-ended stream windows are not covered. The named client's timeout also bounds the body read of raw-interface calls (`Timeout.InfiniteTimeSpan` removes that bound and the whole-call bound with it). |
| `Retry:Enabled` | `bool` | `false` | Opt-in retry pipeline for HTTP requests. Only transient transport failures are retried — a refused, reset or DNS-failed connection and an attempt that exceeds its `Timeout`. A participant answering with a status code (429, 503, a gateway 5xx) is a response rather than an exception and is **not** retried. Only the wait for the response headers is retried: a response whose body stalls, is cut off or exceeds `MaxResponseBodyBytes` after the headers arrived fails the call without another attempt, where the gRPC client also retries a `DeadlineExceeded` that strikes mid-call. The windows of a followed read are retried more narrowly: only a connection that is refused, reset or fails DNS before any response is re-sent, and `Timeout` does not apply to them (see [Streams and Retry](ledger-clients.md#streams-and-retry)). Enabling it buffers each request body in memory so it can be replayed. |
| `Retry:MaxRetryAttempts` | `int` | `3` | Maximum retry attempts once enabled. `0` sends each call once. Must be ≥ 0. |
| `Retry:Delay` | `TimeSpan` | `00:00:00.200` | Base delay between attempts (exponential backoff). Must be between `00:00:00` and one day. |
| `Retry:MaxDelay` | `TimeSpan` | `00:00:30` | Longest single wait between attempts: the exponential backoff stops growing here. Must be at least `Retry:Delay` and at most one day. |
| `Tls:ClientCertificatePemPath` | `string?` | `null` | Path to the PEM file holding the client certificate and any intermediates. Doubles as the key file when `ClientCertificateKeyPemPath` is unset or blank. One client-identity source at most: this, `ClientCertificatePkcs12Path`, or a code-only `ClientCertificate`. |
| `Tls:ClientCertificateKeyPemPath` | `string?` | `null` | Path to the client certificate's private key when it lives in a file of its own. Requires `ClientCertificatePemPath`; an empty or whitespace value selects the combined PEM instead. |
| `Tls:ClientCertificatePkcs12Path` | `string?` | `null` | Path to the PKCS#12 (`.pfx` / `.p12`) file holding the client certificate, its private key and any intermediates. |
| `Tls:ClientCertificatePkcs12Password` | `string?` | `null` | Password protecting `ClientCertificatePkcs12Path`; leave unset for an unprotected file. Requires `ClientCertificatePkcs12Path`. |
| `Tls:ClientCertificate` | `X509Certificate2?` | `null` | **Code-only** — not bindable from configuration. An already-loaded client certificate, which must carry a private key. Stays owned by the caller: it must outlive every client built from these options, and the caller disposes it. |
| `Tls:CertificateAuthorityBundlePemPath` | `string?` | `null` | Path to a PEM bundle of certificate authorities that **replaces** the operating-system trust store for this client rather than adding to it. One authority source at most: this or `CertificateAuthorities`. |
| `Tls:CertificateAuthorities` | `X509Certificate2Collection?` | `null` | **Code-only** — not bindable from configuration. Already-loaded authorities, replacing the OS trust store as above. Rejected at startup when empty — an empty custom trust store rejects every peer. |
| `Tls:RevocationMode` | `X509RevocationMode` | `NoCheck` | How the peer certificate's revocation status is checked: `NoCheck`, `Offline` or `Online`. Undefined numeric values are rejected. It applies on both trust paths: with an authority source, and with the operating-system trust store when none is configured. `Online` fetches the CRL or OCSP response during the TLS handshake, so every new connection needs the authority's revocation endpoint to be reachable; `Offline` reads only what the machine has cached. |
| `Tls:UseOperatingSystemTrust` | `bool` | `false` | States that the peer is validated against the operating-system trust store, which is already what happens with no authority source. It counts as configured TLS and is rejected at startup alongside an authority source. Its use is on the token endpoint's `Tls`, described under authentication. |

## Authentication registration and precedence

Only unkeyed `ITokenProvider` registrations participate in the default selection; keyed providers remain independent.

1. **A pre-existing non-fallback unkeyed provider wins.** `AddCantonStaticAuth("eyJ...")` uses try-add semantics after removing only the exact unauthenticated fallback, and `AddCantonLedger` skips `Canton:Auth` binding entirely when an explicit provider is already present, so leftover auth config cannot fail startup once a provider has been chosen.
2. **`AddCantonLedger` binds `Canton:Auth` when the section has any populated value.** A client-credentials provider is registered and its options validated at startup — half-configured auth (say, `ClientSecret` set but `ClientId` missing) fails loudly instead of silently falling back to unauthenticated.
3. **`AddCantonAuth` and `AddCantonStaticAuth` replace only the exact unkeyed `ITokenProvider.None` singleton instance.** This lets either explicit auth mode replace the unauthenticated fallback installed by a client registration while preserving any pre-existing non-`None` unkeyed provider descriptor without resolving or constructing it.
4. **No provider, no auth config: unauthenticated.** The registration paths fall back to `ITokenProvider.None`; the clients run without credentials and log a warning at construction.

Within client-credentials options, `TokenEndpoint` takes precedence over the `Domain`-derived endpoint when both are set.

```csharp
// Convention-based: Canton:Ledger + Canton:Auth, ITokenProvider resolved per the rules above.
services.AddCantonLedger(configuration);

// Explicit provider — wins over Canton:Auth even if that section is populated.
services.AddCantonStaticAuth("eyJ...");
services.AddCantonLedger(configuration);
```

## `PostConfigure` hooks

The code-only properties above cannot come from `appsettings.json`. When you register from configuration but need them set, add a `PostConfigure` — it runs after configuration binding and before startup validation reads the final value:

```csharp
services.AddLedgerClient(configuration.GetSection("Canton:Ledger"));
services.PostConfigure<LedgerClientOptions>(options =>
    options.ConfigureChannel = channel => channel.HttpHandler = myPooledHandler);
```

(When you configure in code anyway, the `Action<TOptions>` overloads — `AddLedgerClient(o => ...)`, `AddPqsClient(o => ...)` — do the same without a separate hook.)

## Health checks

Each client package ships an `IHealthChecksBuilder` extension; each takes optional `name`, `failureStatus`, `tags`, and `timeout` parameters.

| Extension | Default name | Probe | Requires |
|---|---|---|---|
| `AddLedgerClient()` (`Canton.Ledger.Grpc.Client`) | `canton-ledger` | Queries the ledger end over gRPC through the gRPC client's own registration, so a host wiring both transports probes the gRPC endpoint specifically. Not gated behind participant-admin rights, so a healthy least-privilege deployment reports healthy. | `AddLedgerClient(...)` or `AddCantonLedger(...)` registered |
| `AddRestLedgerClient()` (`Canton.Ledger.Rest.Client`) | `canton-ledger-rest` | Queries the ledger end over HTTP through the REST adapter's own registration, so a host wiring both transports probes the HTTP endpoint specifically. Not gated behind participant-admin rights. | `AddRestLedgerClient(...)` registered |
| `AddPqsClient()` (`Canton.Ledger.Pqs.Client`) | `pqs` | Opens a connection from the registered unkeyed `NpgsqlDataSource` when there is one, as the client does, and otherwise from the configured `ConnectionString`, then runs `SELECT 1`. | `PqsClientOptions` registered |

```csharp
services.AddCantonLedger(configuration);
services.AddPqsClient(configuration.GetSection("Canton:Pqs"));

services.AddHealthChecks()
    .AddLedgerClient(tags: ["ready"])
    .AddPqsClient(tags: ["ready"]);
```

## See also

- [Architecture overview](architecture-overview.md) — how the codegen pipeline, `Daml.Runtime`, and the client packages fit together.
- The root `README.md` — the `dpm codegen-cs` command line and its emitter options.
- [Observability](observability.md) — the `ActivitySource` names, `AddCantonLedgerInstrumentation()`, and `traceparent` propagation across transports.
- The per-package READMEs under `src/` — shipped inside each NuGet package — for the API surface of each client.
