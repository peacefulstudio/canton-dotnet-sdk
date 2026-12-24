// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.ComponentModel.DataAnnotations;
using Canton.Ledger.Kernel.Resilience;
using Canton.Ledger.Kernel.Security;
using Canton.Ledger.Kernel.Validation;

namespace Canton.Ledger.Rest.Client;

/// <summary>
/// Configuration options for the JSON Ledger API client, mirroring the gRPC side's
/// <c>LedgerClientOptions</c> for the REST transport.
/// </summary>
public sealed class RestLedgerClientOptions : IValidatableObject
{
    /// <summary>
    /// The JSON Ledger API base address (e.g., "https://localhost:7575"), an absolute <c>http</c> or
    /// <c>https</c> URI that validation requires at startup.
    /// </summary>
    [Required]
    public required string HttpAddress { get; set; }

    /// <summary>
    /// The user ID for command submissions (Ledger API v2). Optional: when omitted, the
    /// participant derives it from the caller's access token.
    /// </summary>
    public string? UserId { get; set; }

    /// <summary>
    /// The deadline each attempt of a call is granted when its caller supplies no <c>timeout</c>,
    /// mirroring <c>LedgerClientOptions.Timeout</c> on the gRPC client. Defaults to 30 seconds;
    /// <see langword="null"/> applies no SDK-side deadline, leaving the caller's
    /// <see cref="CancellationToken"/> and the named <see cref="HttpClient"/>'s own
    /// <see cref="HttpClient.Timeout"/> as the only bounds. A <c>timeout</c> supplied on a call takes
    /// precedence.
    /// </summary>
    /// <remarks>
    /// This is a <em>per-attempt</em> deadline: when <see cref="Retry"/> is enabled, every attempt is
    /// granted a fresh budget rather than sharing one across the retry sequence, and an attempt that
    /// outlasts it is retried like any other transient failure. The worst case for one call is
    /// therefore the timeout times one more than <see cref="RetryOptions.MaxRetryAttempts"/>, plus
    /// the backoff between attempts; a caller who needs a hard cap passes a
    /// <see cref="CancellationToken"/>. The deadline bounds the wait for the participant's answer, and
    /// reading a response body that has begun to arrive gets a fresh budget of the same length. The
    /// named <see cref="HttpClient"/>'s own <see cref="HttpClient.Timeout"/> still bounds the whole
    /// call, retries included, and the raw APIs from <c>AddRestLedgerRawApis</c> and the stream
    /// windows of a followed read are not subject to this deadline.
    /// </remarks>
    public TimeSpan? Timeout { get; set; } = DefaultTimeout;

    internal static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The opt-in retry pipeline applied to each HTTP request. Disabled by default, so the client's
    /// transport behavior is unchanged unless a consumer explicitly opts in. Only transient
    /// transport failures are retried — a refused, reset, or DNS-failed connection
    /// (<see cref="HttpRequestException"/>) and a client-side request timeout, the HTTP analogues of
    /// the gRPC client's <c>Unavailable</c>/<c>DeadlineExceeded</c>. Retries reuse the stable
    /// <c>command_id</c> fixed above the retry boundary, so ledger-side deduplication makes a
    /// resubmission idempotent — the pipeline itself confers no idempotency.
    /// </summary>
    /// <remarks>
    /// Retry differs from the gRPC pipeline in one deliberate, consumer-visible way. A participant
    /// that answers with a status code — 429, 503, a gateway 5xx — is <em>not</em> retried: on HTTP
    /// that is a response rather than an exception, and the kernel's transient-failure predicate
    /// classifies exceptions only. For example, Canton 3.6 classifies
    /// <c>INDEX_DB_SQL_NETWORK_TIMEOUT_ERROR</c> as transient: the gRPC client retries it as
    /// <c>UNAVAILABLE</c>, while this client surfaces the HTTP 503.
    /// <para>
    /// As in the gRPC client, a retried submission rejected as <c>DUPLICATE_COMMAND</c> because its
    /// first attempt already committed is resolved to success by reading the committed transaction
    /// at the rejection's <c>completion_offset</c>. When the rejection carries no usable
    /// <c>completion_offset</c>, reports <c>accepted</c> as <c>false</c>, or the read fails, the
    /// <c>DUPLICATE_COMMAND</c> error is surfaced unchanged.
    /// </para>
    /// <para>
    /// Only the wait for the response headers is retried. Once the headers have arrived the attempt is
    /// final: a body that stalls past the attempt's deadline, is cut by a dropped connection, or exceeds
    /// <see cref="MaxResponseBodyBytes"/> fails the call without another attempt, whereas the gRPC
    /// client retries a <c>DeadlineExceeded</c> wherever in the call it occurs.
    /// </para>
    /// <para>
    /// A followed read's stream windows are retried more narrowly, and this is where the transports
    /// differ for a stream. A window request that fails before any response with an
    /// <see cref="HttpRequestException"/> — a refused or reset connection, a DNS failure — is re-sent
    /// unchanged, with the same begin offset, so the subscriber sees neither a gap nor a repeat and a
    /// brief participant restart can pass unnoticed. Every other failure ends the stream with a terminal
    /// <c>StreamError</c>: a status-code answer, a body that fails after its headers arrived, a failing
    /// token provider, and the named <see cref="HttpClient"/>'s own <see cref="HttpClient.Timeout"/>, which
    /// is the only bound on a window that never answers and is not retried. The gRPC client never retries a
    /// stream: the same restart ends its stream with a terminal <c>StreamError</c>.
    /// </para>
    /// <para>
    /// A call made through the raw Refit interfaces from <c>AddRestLedgerRawApis</c> is never retried,
    /// because the client cannot tell whether it is idempotent; make it inside a
    /// <see cref="Canton.Ledger.Kernel.Resilience.RawCallReplay.Allow"/> scope to opt it in.
    /// </para>
    /// <para>
    /// Enabling retries also makes each request body buffered in memory before the first attempt,
    /// so it can be replayed on the next one. Command submissions are small enough for this to be
    /// irrelevant, but a caller pushing very large bodies through this client — a DAR upload, say —
    /// should weigh that cost before opting in.
    /// </para>
    /// </remarks>
    public RetryOptions Retry { get; set; } = new();

    /// <summary>
    /// The TLS material the client presents as its own identity and accepts as trust anchors,
    /// applied to the <see cref="HttpClient"/> named
    /// <see cref="ServiceCollectionExtensions.HttpClientName"/>. Unconfigured by default, so the
    /// client validates the participant against the operating system trust store and presents no
    /// client certificate unless a consumer opts in. Configured TLS requires an <c>https</c>
    /// <see cref="HttpAddress"/>; validation rejects material that an <c>http</c> client would
    /// silently ignore.
    /// </summary>
    /// <remarks>
    /// A host that supplies a primary handler of its own for the named client — through
    /// <c>services.AddHttpClient(ServiceCollectionExtensions.HttpClientName)</c> and one of the
    /// <c>ConfigurePrimaryHttpMessageHandler</c> overloads that hand back a handler — overrides
    /// anything set here. Configuring that same named client for an unrelated concern through an
    /// overload that adjusts the handler already in place, such as <c>UseSocketsHttpHandler</c>,
    /// keeps it. See <see cref="ServiceCollectionExtensions.HttpClientName"/> for what that costs
    /// and where the guarantee stops.
    /// </remarks>
    public TlsOptions Tls { get; set; } = new();

    /// <summary>
    /// The <see cref="StreamWindowLimit"/> a client applies when a consumer configures none:
    /// <c>200</c>, the value Canton documents as the default of a participant's
    /// <c>http-list-max-elements-limit</c>.
    /// </summary>
    public const long DefaultStreamWindowLimit = 200L;

    /// <summary>
    /// The <see cref="StreamWindowIdleTimeout"/> a client applies when a consumer configures none:
    /// 250 milliseconds. A live tail delivers an entry only once its window closes, so this bounds
    /// how far a followed stream trails the ledger; the repository's LocalNet benchmarks measured
    /// live-tail delivery at about 2.56 s with a two-second window and about 0.6–0.7 s with this one.
    /// </summary>
    public static readonly TimeSpan DefaultStreamWindowIdleTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Caps how many entries one window of a looped read returns, sent as the <c>limit</c> query
    /// parameter on every window the pagination loop opens — <c>POST /v2/updates</c> and
    /// <c>POST /v2/commands/completions</c> — and as the <c>maxPageSize</c> of every page of an
    /// ACS snapshot read over <c>POST /v2/state/active-contracts-page</c>. Defaults to
    /// <see cref="DefaultStreamWindowLimit"/>.
    /// </summary>
    /// <remarks>
    /// Canton documents that an explicit <c>limit</c> at or below the participant's
    /// <c>http-list-max-elements-limit</c> never produces the <c>413 Content Too Large</c> that an
    /// unbounded request can, and that the participant's own cap defaults to 200 — so the default
    /// here rides a default-configured participant without tripping it. A participant configured
    /// below this value answers the first window with a 413, which reaches the caller as a terminal
    /// in-band stream error naming this option; lower it to match that participant.
    /// <para>
    /// The ACS snapshot reads every page, so this bounds each page, never the snapshot. A
    /// LocalNet participant running Canton 3.5.18 rejects a <c>maxPageSize</c> above 10000 with
    /// a terminal in-band stream error on the first page. The number is observed on that
    /// participant, not documented by Canton, so it is a value to measure against the
    /// deployment rather than a contract to configure against.
    /// </para>
    /// </remarks>
    public long StreamWindowLimit { get; set; } = DefaultStreamWindowLimit;

    /// <summary>
    /// How long the participant holds one window open once no further entry arrives, sent as the
    /// <c>stream_idle_timeout_ms</c> query parameter on every window of an open-ended read and
    /// rounded down to whole milliseconds. Must be at least one millisecond, so the value sent is never
    /// <c>0</c>. A read with an end offset sends none. Defaults to
    /// <see cref="DefaultStreamWindowIdleTimeout"/>.
    /// </summary>
    /// <remarks>
    /// Canton's documentation states that a window carrying neither an end offset nor this timeout
    /// never closes, so the client sends it on every window of an open-ended read. This bounds how long a single request blocks on
    /// a quiet ledger, so a consumer following a stream trades window latency against request volume
    /// here: the 250 ms default favours latency, and a quiet followed stream costs about four
    /// requests a second. Raise it — two seconds is the <c>http-list-wait-time</c> Canton's worked
    /// example uses — where request volume matters more than how far a live tail trails the ledger.
    /// <para>
    /// That trade has a ceiling the participant imposes rather than answers: a LocalNet participant
    /// running Canton 3.5.11 abandons a request it has held for twenty seconds and replies
    /// <c>503</c> with a "not able to produce a timely response" body, which reaches the caller as a
    /// terminal in-band stream error. The number is observed on that participant, not documented by
    /// Canton and not validated here, so it is a value to measure against the deployment rather than
    /// a contract to configure against. Raising this option past a participant's own request timeout
    /// ends the stream instead of holding the window longer.
    /// </para>
    /// <para>
    /// The participant's hold is a followed stream's pacing. The pagination loop reopens a window as
    /// soon as the previous one answers, so a participant honouring this timeout sets the request rate
    /// on its own and the client adds no delay to a window that legitimately answers fast. A participant
    /// that ignores it is reported and then paced: the loop logs a warning once a hundred consecutive
    /// windows come back neither advancing the offset nor held, and again at each doubling of that run,
    /// and from the hundredth such window on waits this timeout before reopening each further window.
    /// The waiting stops once a window advances the offset or is held, and a caller's cancellation ends a wait at once.
    /// </para>
    /// <para>
    /// The named <see cref="HttpClient"/>'s own <see cref="HttpClient.Timeout"/> (100 seconds unless the
    /// host changes it) bounds every window, so this timeout must be strictly below it: a value equal
    /// to it or above it is refused when the named client is first created, and at startup in a host,
    /// instead of ending every quiet window as a <c>NoResponse</c> stream error. A named client with an
    /// infinite <see cref="HttpClient.Timeout"/> imposes no limit.
    /// </para>
    /// <para>
    /// A window counts as held when it stays open for at least half of this timeout: a participant
    /// that honours the parameter holds a quiet window for nearly all of it, one that ignores it
    /// answers at once, and half separates the two with room for network and scheduling jitter.
    /// </para>
    /// </remarks>
    public TimeSpan StreamWindowIdleTimeout { get; set; } = DefaultStreamWindowIdleTimeout;

    /// <summary>
    /// The most bytes the client reads from one response body, for every typed call and every
    /// window or page of a looped read. Defaults to 104857600 (100 MiB), the gRPC client's
    /// <c>MaxMessageSize</c>. The bytes actually read are counted as they arrive, so a body that
    /// declares no <c>Content-Length</c>, or a smaller one than it sends, is stopped at the cap too.
    /// Must be positive.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A body over the cap is reported as <c>TransportStatus.UndecodableBody</c> and the
    /// commit state of the call's kind: <c>CommitState.NotCommitted</c> for a read,
    /// <c>CommitState.Committed</c> for a write whose success implies its effect, and
    /// <c>CommitState.Unknown</c> for a submission the participant only accepted. A looped
    /// read ends with a terminal in-band stream error. An error response over the cap still
    /// surfaces its HTTP status, with the body dropped. Raise it for a deployment that
    /// legitimately returns larger bodies, such as a very large DAR download or a window of very
    /// large contracts; lower <see cref="StreamWindowLimit"/> first, which shrinks each window.
    /// </para>
    /// <para>
    /// It is also the budget of one paginated administrative listing
    /// (<c>ListKnownPartiesAsync</c>, <c>ListUsersAsync</c>, <c>ListVettedPackagesAsync</c>): the
    /// bodies of the pages of one call may hold, summed, at most this many bytes. A listing over the
    /// budget fails like a body over the cap, with <c>TransportStatus.UndecodableBody</c> and
    /// <c>CommitState.NotCommitted</c>, and requests no further page.
    /// </para>
    /// </remarks>
    public long MaxResponseBodyBytes { get; set; } = DefaultMaxResponseBodyBytes;

    internal const long DefaultMaxResponseBodyBytes = 100L * 1024 * 1024;

    /// <summary>
    /// Whether the client's admin spans and logs carry the identifiers of the call they trace: the
    /// <c>canton.user_id</c> span tag, the party and user ids in the <c>Party allocated</c>,
    /// <c>User created</c>, <c>Rights granted</c> and <c>Rights revoked</c> log lines, and the
    /// server's error message in the status of a failed call's span and in a separate <c>Debug</c>
    /// record beside each stream-window and retried-duplicate warning, which carries the HTTP status
    /// either way. Off by default, so anyone with
    /// read access to the tracing backend or the logs cannot read who the participant administers;
    /// every other span attribute is emitted either way. Off, the log lines omit the id and a
    /// failed call's span status carries the HTTP status, such as <c>404</c>, instead of the server's
    /// message, which can name a party, user or contract, those <c>Debug</c> records are not written, and every logged
    /// exception is recorded as a redaction
    /// wrapper whose <c>exception.type</c> is the wrapper, whose message is the original type's full name
    /// and whose stack is the original's, because decode-failure messages embed contract ids. Alerting
    /// that keys on the original <c>exception.type</c> needs this option on.
    /// </summary>
    /// <remarks>
    /// Mirrors <c>LedgerClientOptions.EmitPartyAndContractSpanTags</c> on the gRPC client. Opt in
    /// only where the tracing backend and the logs are trusted with the same data as the ledger
    /// itself: the identifiers are exported verbatim, with no hashing or truncation.
    /// </remarks>
    public bool EmitPartyAndContractSpanTags { get; set; }

    /// <summary>
    /// Recurses into <see cref="Retry"/> and <see cref="Tls"/> so their validation runs under the
    /// same <c>ValidateDataAnnotations().ValidateOnStart()</c> pipeline as this type — runtime
    /// data-annotation validation does not descend into nested options on its own — surfacing a
    /// misconfigured retry pipeline or an incoherent set of TLS material at startup rather than at
    /// the first request.
    /// </summary>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var results = new List<ValidationResult>();
        var addressFailure = AddressValidation.RequireAbsoluteHttpUri(
            HttpAddress, nameof(HttpAddress), "https://localhost:7575");
        if (addressFailure is not null)
        {
            results.Add(addressFailure);
        }

        Validator.TryValidateObject(
            Retry, new ValidationContext(Retry), results, validateAllProperties: true);
        Validator.TryValidateObject(
            Tls, new ValidationContext(Tls), results, validateAllProperties: true);

        if (Tls.IsConfigured
            && Uri.TryCreate(HttpAddress, UriKind.Absolute, out var endpoint)
            && endpoint.Scheme == Uri.UriSchemeHttp)
        {
            results.Add(new ValidationResult(
                $"{nameof(Tls)} is configured, but {nameof(HttpAddress)} uses plaintext http. "
                + "TLS identity and trust settings require https.",
                [nameof(Tls), nameof(HttpAddress)]));
        }

        if (Timeout is { } timeout && timeout <= TimeSpan.Zero)
        {
            results.Add(new ValidationResult(
                $"{nameof(Timeout)} must be positive when set, but was {timeout}.",
                [nameof(Timeout)]));
        }

        if (StreamWindowLimit <= 0)
        {
            results.Add(new ValidationResult(
                $"{nameof(StreamWindowLimit)} must be positive, but was {StreamWindowLimit}.",
                [nameof(StreamWindowLimit)]));
        }

        if (StreamWindowIdleTimeout < TimeSpan.FromMilliseconds(1))
        {
            results.Add(new ValidationResult(
                $"{nameof(StreamWindowIdleTimeout)} must be at least 1 millisecond, the unit the JSON API reads "
                + $"as stream_idle_timeout_ms, but was {StreamWindowIdleTimeout}.",
                [nameof(StreamWindowIdleTimeout)]));
        }

        if (MaxResponseBodyBytes <= 0)
        {
            results.Add(new ValidationResult(
                $"{nameof(MaxResponseBodyBytes)} must be positive, but was {MaxResponseBodyBytes}.",
                [nameof(MaxResponseBodyBytes)]));
        }

        return results;
    }
}
