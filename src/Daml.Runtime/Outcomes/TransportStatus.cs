// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Daml.Runtime.Serialization;

namespace Daml.Runtime.Outcomes;

/// <summary>
/// What the transport said about a failed ledger call or stream. Discriminated union: callers
/// <c>switch</c> on the concrete subtype, so a gRPC status, an HTTP status, a REST call that got
/// no answer and a response whose body could not be decoded are four distinct values and never
/// one integer read four ways.
/// </summary>
/// <remarks>
/// <list type="bullet">
///   <item><see cref="Grpc"/> — the gRPC transport's own status for the call.</item>
///   <item><see cref="Http"/> — the HTTP status the participant actually answered with.</item>
///   <item><see cref="NoResponse"/> — no complete response. On REST, the connection failed or the deadline expired
///   before the participant finished answering. On gRPC, a call that was never sent because the bearer
///   token could not be acquired, or a snapshot read whose client-side timeout expired; every other gRPC
///   failure, a deadline overrun included, reports <see cref="Grpc"/> with the status code.</item>
///   <item><see cref="UndecodableBody"/> — the participant answered, but the client could not
///   decode what it sent.</item>
/// </list>
/// Serializes through <see cref="System.Text.Json"/> as the arm's own object with a
/// <c>"$case"</c> discriminator naming the arm, e.g. <c>{"$case":"Grpc","StatusCode":14}</c>.
/// </remarks>
[JsonConverter(typeof(TransportStatusJsonConverterFactory))]
[AbsenceBindsAnUnstatedValue]
public abstract record TransportStatus
{
    /// <summary>Sealed; new variants live alongside the existing ones.</summary>
    private protected TransportStatus() { }

    /// <summary>The gRPC transport reported a status for the call.</summary>
    /// <param name="StatusCode">The gRPC status the call ended with.</param>
    public sealed record Grpc(GrpcStatusCode StatusCode) : TransportStatus;

    /// <summary>The participant answered over HTTP with a status the client treats as a failure.</summary>
    /// <param name="StatusCode">The HTTP status of the participant's response.</param>
    public sealed record Http(HttpStatusCode StatusCode) : TransportStatus;

    /// <summary>
    /// The call got no complete response to report a status from. On the REST transport that is
    /// a connection failure, or a deadline expiring, before the participant finished answering —
    /// including partway through reading the response body. On the gRPC transport it is a
    /// call that was never sent (the bearer token could not be acquired, so the request never
    /// left the client) or a snapshot read whose client-side timeout expired. A call that throws
    /// reports <c>NotCommitted</c> in both. A call that returns it as an <c>InfraError</c> outcome does
    /// not say whether it was sent, so <c>OneOrThrow</c> and <c>ThrowIfError</c> throw a
    /// <c>LedgerOperationException</c> whose commit state is <c>Unknown</c>, even when the call was never
    /// sent. Every other gRPC failure, a
    /// deadline overrun included, is <see cref="Grpc"/> with the status code, so branch on the
    /// error category and the commit state for an answer that holds on both transports.
    /// </summary>
    public sealed record NoResponse : TransportStatus;

    /// <summary>
    /// The participant answered, but the client could not decode the payload it sent — the call
    /// itself succeeded at the transport level.
    /// </summary>
    public sealed record UndecodableBody : TransportStatus;
}

internal sealed class TransportStatusJsonConverterFactory : JsonConverterFactory, IDiscriminatedUnionJsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert == typeof(TransportStatus) || typeToConvert.BaseType == typeof(TransportStatus);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        new TransportStatusJsonConverter();
}

internal sealed class TransportStatusJsonConverter : JsonConverter<TransportStatus>
{
    private static readonly IReadOnlyDictionary<string, Type> Cases = new Dictionary<string, Type>
    {
        [nameof(TransportStatus.Grpc)] = typeof(TransportStatus.Grpc),
        [nameof(TransportStatus.Http)] = typeof(TransportStatus.Http),
        [nameof(TransportStatus.NoResponse)] = typeof(TransportStatus.NoResponse),
        [nameof(TransportStatus.UndecodableBody)] = typeof(TransportStatus.UndecodableBody),
    };

    public override TransportStatus Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        DiscriminatedUnionJson.Read<TransportStatus>(ref reader, options, Cases, nameof(TransportStatus));

    public override void Write(Utf8JsonWriter writer, TransportStatus value, JsonSerializerOptions options) =>
        DiscriminatedUnionJson.Write(writer, value, options, nameof(TransportStatus));
}
