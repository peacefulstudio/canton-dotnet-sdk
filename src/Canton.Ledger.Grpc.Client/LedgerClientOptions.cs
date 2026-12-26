// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.ComponentModel.DataAnnotations;
using Canton.Ledger.Kernel.Resilience;
using Canton.Ledger.Kernel.Security;
using Canton.Ledger.Kernel.Validation;
using Grpc.Net.Client;

namespace Canton.Ledger.Grpc.Client;

/// <summary>
/// Configuration options for the Ledger API client.
/// </summary>
public sealed class LedgerClientOptions : IValidatableObject
{
    /// <summary>
    /// The gRPC endpoint address (e.g., "https://localhost:5001"), an absolute <c>http</c> or
    /// <c>https</c> URI that validation requires at startup. An <c>http</c> address opens a
    /// cleartext channel: when a token-issuing
    /// <see cref="Canton.Ledger.Abstractions.ITokenProvider"/> is configured, bearer
    /// tokens are sent in cleartext, readable by anyone on the network path, and the client
    /// logs a warning at construction. Use <c>https</c> for anything beyond local development.
    /// </summary>
    [Required]
    public required string GrpcAddress { get; set; }

    /// <summary>
    /// The user ID for command submissions (Ledger API v2).
    /// </summary>
    public string? UserId { get; set; }

    /// <summary>
    /// Maximum message size in bytes. Default is 100MB.
    /// </summary>
    /// <remarks>
    /// It is also the budget of one paginated administrative listing
    /// (<c>ListKnownPartiesAsync</c>, <c>ListUsersAsync</c>, <c>ListVettedPackagesAsync</c>): the
    /// serialized pages of one call may hold, summed, at most this many bytes. A listing over the
    /// budget throws <c>LedgerOperationException</c> with <c>TransportStatus.UndecodableBody</c> and
    /// <c>CommitState.NotCommitted</c>, and requests no further page. Raise it to list a larger
    /// participant.
    /// <para>
    /// A single response message larger than this is refused: a throwing call raises
    /// <c>LedgerOperationException</c> with <c>TransportStatus.UndecodableBody</c> and a
    /// <see cref="Canton.Ledger.Abstractions.ResponseTooLargeException"/> as <c>InnerException</c>, a
    /// <c>Try*</c> write returns an <c>InfraError</c> with the same status, and a stream ends with a
    /// terminal <c>StreamError</c> carrying it. <c>CommitState</c> is <c>NotCommitted</c> for a read and
    /// <c>Unknown</c> for a write, because the participant's own status follows the message and is
    /// never read. The call is not retried.
    /// </para>
    /// </remarks>
    public int MaxMessageSize { get; set; } = 100 * 1024 * 1024;

    /// <summary>
    /// Interval between HTTP/2 keep-alive pings sent on the gRPC connection so a silently dropped
    /// connection behind a NAT or L4 load balancer surfaces promptly instead of leaving a long-running
    /// <c>SubscribeAsync</c>/<c>CompletionStreamAsync</c> reader hung forever. Default is 60 seconds.
    /// Must be at least 1 second, or <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> to send no
    /// pings; any other value fails options validation at startup.
    /// </summary>
    public TimeSpan KeepAlivePingDelay { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How long a keep-alive ping waits for its acknowledgement before the connection is treated as
    /// dead and the stream fails. Default is 20 seconds. Must be at least 1 second, or
    /// <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> to wait without limit; any other value
    /// fails options validation at startup.
    /// </summary>
    public TimeSpan KeepAlivePingTimeout { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Optional hook to tune the <see cref="GrpcChannelOptions"/> the client builds — for example to
    /// adjust the <see cref="System.Net.Http.SocketsHttpHandler"/> it already created, or to set a
    /// channel option the SDK does not expose. It runs after the SDK applies its defaults (message
    /// sizes and keep-alive), so anything it sets wins over them, up to and including replacing
    /// <see cref="GrpcChannelOptions.HttpHandler"/> outright — see the remarks before doing so. That
    /// includes <see cref="Tls"/>: the typed TLS material is on the handler before this hook runs, so
    /// a hook that assigns <see cref="System.Net.Http.SocketsHttpHandler.SslOptions"/> replaces it.
    /// </summary>
    /// <remarks>
    /// Microsoft's own gRPC client-certificate sample assigns an
    /// <see cref="System.Net.Http.HttpClientHandler"/> to
    /// <see cref="GrpcChannelOptions.HttpHandler"/>, replacing the handler this client built rather
    /// than adjusting it. A hook copied from that sample therefore drops the keep-alive settings
    /// <see cref="KeepAlivePingDelay"/> and <see cref="KeepAlivePingTimeout"/> configure alongside the
    /// TLS material, and a silently dropped keep-alive surfaces only as a long-running stream hanging
    /// on a connection that died behind a NAT. Configure the handler this client built —
    /// <c>(SocketsHttpHandler)options.HttpHandler!</c> — rather than assigning a new one.
    /// The same goes for redirects: the handler this client built does not follow them, so a
    /// participant answering a call with an HTTP redirect fails the call instead of having it
    /// replayed against another endpoint, and a replacement handler follows redirects again unless
    /// its <see cref="System.Net.Http.SocketsHttpHandler.AllowAutoRedirect"/> is <see langword="false"/>.
    /// </remarks>
    public Action<GrpcChannelOptions>? ConfigureChannel { get; set; }

    /// <summary>
    /// Optional timeout for gRPC calls. Must be positive when set; <see langword="null"/> applies no
    /// SDK-side deadline. Defaults to 30 seconds.
    /// </summary>
    /// <remarks>
    /// This is a <em>per-attempt</em> deadline: when <see cref="Retry"/> is enabled, every retry
    /// attempt is granted a fresh <see cref="Timeout"/> budget rather than sharing one budget across
    /// the whole retry sequence. The overall wall-clock ceiling on a retried call is therefore the
    /// caller's <see cref="System.Threading.CancellationToken"/> (which halts retries promptly) plus
    /// the finite attempt count and exponential backoff — not this single deadline.
    /// </remarks>
    public TimeSpan? Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The opt-in retry pipeline applied to each unary RPC. Disabled by default, so the
    /// client's transport behavior is unchanged unless a consumer explicitly opts in. Only transient
    /// transport failures (gRPC <c>Unavailable</c> / <c>DeadlineExceeded</c>) are retried; Daml
    /// business errors and non-transient status codes are surfaced without retry. Retries reuse the
    /// stable <c>command_id</c> fixed above the retry boundary, so ledger-side deduplication makes a
    /// resubmission idempotent — the pipeline itself confers no idempotency.
    /// </summary>
    /// <remarks>
    /// A first attempt can commit while its response is lost; the participant then rejects the
    /// resubmission with <c>DUPLICATE_COMMAND</c> even though the intended ledger change succeeded.
    /// On the <c>Try*</c> submission paths the client maps that rejection back to success: it reads
    /// the <c>completion_offset</c> from the rejection's error metadata, point-reads the committed
    /// transaction via <see cref="LedgerClient.GetUpdateByOffsetAsync"/>, and surfaces it as the
    /// success outcome. The mapping applies only when this pipeline actually retried the submission —
    /// a first-attempt <c>DUPLICATE_COMMAND</c> from a caller-chosen <c>command_id</c> is a genuine
    /// caller error and stays a <c>DamlError</c>, as does a retried rejection whose metadata carries
    /// no usable <c>completion_offset</c> or reports <c>accepted</c> as <c>false</c>, or whose point
    /// read fails.
    /// </remarks>
    public RetryOptions Retry { get; set; } = new();

    /// <summary>
    /// The TLS material this client presents as its own identity and accepts as trust anchors.
    /// Unconfigured by default, so the channel negotiates TLS exactly as it did before — server
    /// authentication against the operating system trust store, no client certificate — and nothing
    /// is applied to the handler at all. Configuring it projects the material onto the
    /// <see cref="System.Net.Http.SocketsHttpHandler.SslOptions"/> of the handler the client builds,
    /// which is what a Canton participant demanding mutual TLS requires. Configured TLS requires an
    /// <c>https</c> <see cref="GrpcAddress"/>; validation rejects material that an <c>http</c>
    /// channel would silently ignore.
    /// </summary>
    /// <remarks>
    /// This is applied before <see cref="ConfigureChannel"/> runs, so a host that sets
    /// <see cref="System.Net.Http.SocketsHttpHandler.SslOptions"/> from that hook — or replaces the
    /// handler outright — overrides everything configured here.
    /// </remarks>
    public TlsOptions Tls { get; set; } = new();

    /// <summary>
    /// Whether the client's spans and admin logs carry the party, contract and user identifiers of
    /// the call they trace: <c>canton.submitter.act_as</c>, <c>canton.submitter.read_as</c>,
    /// <c>canton.party_id</c>, <c>canton.party_id_hint</c>, <c>daml.contract_id</c> and
    /// <c>canton.user_id</c> on spans, and the party and user ids in the <c>Party allocated</c>,
    /// <c>User created</c>, <c>Rights granted</c> and <c>Rights revoked</c> log lines. Off by
    /// default, so anyone with read access to the tracing backend or the logs cannot read who
    /// transacted on which contract or whom the participant administers; every other span
    /// attribute is emitted either way. A failed call's span status carries the server's status detail
    /// only when this is on, and its <c>Submit failed</c> warning and the stream-failure warnings
    /// carry the gRPC status code either way: on, the detail, which can name a party or contract, is
    /// logged in a separate <c>Debug</c> record. Off, it is not logged at all, and every logged exception is
    /// recorded as a redaction wrapper whose <c>exception.type</c> is the wrapper, whose message is the
    /// original type's full name and whose stack is the original's, because decode-failure messages embed
    /// contract ids. Alerting that keys on the original <c>exception.type</c> needs this option on.
    /// </summary>
    /// <remarks>
    /// Opt in only where the tracing backend is trusted with the same data as the ledger itself:
    /// the identifiers are exported verbatim, with no hashing or truncation.
    /// </remarks>
    public bool EmitPartyAndContractSpanTags { get; set; }

    /// <summary>
    /// Recurses into <see cref="Retry"/> and <see cref="Tls"/> so their validation runs under the same
    /// <c>ValidateDataAnnotations().ValidateOnStart()</c> pipeline as this type — runtime
    /// data-annotation validation does not descend into nested options on its own — surfacing a
    /// misconfigured retry pipeline or an incoherent TLS combination at startup rather than at the
    /// first RPC or the first handshake.
    /// </summary>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var nestedResults = new List<ValidationResult>();
        var addressFailure = AddressValidation.RequireAbsoluteHttpUri(
            GrpcAddress, nameof(GrpcAddress), "https://localhost:5001");
        if (addressFailure is not null)
        {
            nestedResults.Add(addressFailure);
        }

        Validator.TryValidateObject(
            Retry, new ValidationContext(Retry), nestedResults, validateAllProperties: true);
        Validator.TryValidateObject(
            Tls, new ValidationContext(Tls), nestedResults, validateAllProperties: true);

        if (Tls.IsConfigured
            && Uri.TryCreate(GrpcAddress, UriKind.Absolute, out var endpoint)
            && endpoint.Scheme == Uri.UriSchemeHttp)
        {
            nestedResults.Add(new ValidationResult(
                $"{nameof(Tls)} is configured, but {nameof(GrpcAddress)} uses plaintext http. "
                + "TLS identity and trust settings require https.",
                [nameof(Tls), nameof(GrpcAddress)]));
        }

        if (Timeout is { } timeout && timeout <= TimeSpan.Zero)
        {
            nestedResults.Add(new ValidationResult(
                $"{nameof(Timeout)} must be positive when set, but was {timeout}.",
                [nameof(Timeout)]));
        }

        AddKeepAliveFailure(nestedResults, KeepAlivePingDelay, nameof(KeepAlivePingDelay));
        AddKeepAliveFailure(nestedResults, KeepAlivePingTimeout, nameof(KeepAlivePingTimeout));

        return nestedResults;
    }

    private static void AddKeepAliveFailure(List<ValidationResult> results, TimeSpan value, string option)
    {
        if (value >= TimeSpan.FromSeconds(1) || value == System.Threading.Timeout.InfiniteTimeSpan)
            return;

        results.Add(new ValidationResult(
            $"{option} must be at least 1 second, or Timeout.InfiniteTimeSpan, but was {value}.",
            [option]));
    }
}
