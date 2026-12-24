// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Daml.Runtime;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using Daml.Runtime.Streams;
using Xunit;

namespace Canton.Ledger.Testing.Helpers;

/// <summary>
/// Which terminal <c>StreamError</c> arm a transport hands back: the update stream and the ACS
/// snapshot, each over a template and over an interface, plus the completion stream.
/// </summary>
public enum StreamFaultArm
{
    UpdateStream,
    InterfaceUpdateStream,
    ActiveContracts,
    InterfaceActiveContracts,
    CompletionStream,
}

/// <summary>
/// What a transport's terminal <c>StreamError</c> reports about a fault, read off whichever arm
/// the fault arrived on.
/// </summary>
/// <param name="Status">The transport status the arm carries.</param>
/// <param name="Category">The classified category, or <c>null</c> when the participant named none.</param>
/// <param name="ErrorId">The participant's error code, or <c>null</c> when none was attached.</param>
public sealed record ObservedStreamFault(TransportStatus Status, DamlErrorCategory? Category, string? ErrorId);

/// <summary>
/// A participant failure the transport is asked to answer a stream call with. A transport maps
/// <see cref="ErrorId"/> onto its own wire: both literal codes below are
/// <see cref="DamlErrorCategory.ContentionOnSharedResources"/> faults the participant answers
/// <c>ABORTED</c> over gRPC and <c>409</c> over REST, so a transport that encodes either one
/// differently from the other has diverged.
/// </summary>
/// <param name="ErrorId">The participant's error code, or <c>null</c> for a failure carrying no structured error.</param>
public sealed record ParticipantFault(string? ErrorId)
{
    public static ParticipantFault StaleStreamAuthorization { get; } = new("STALE_STREAM_AUTHORIZATION");

    public static ParticipantFault ParticipantBackpressure { get; } = new("PARTICIPANT_BACKPRESSURE");

    public static ParticipantFault WithoutStructuredError { get; } = new((string?)null);
}

/// <summary>
/// Behavioural parity suite over the participant error code a terminal <c>StreamError</c> carries.
/// Two participant faults of one status and one category are told apart only by their error code,
/// which is what separates a stream a reopen repairs from one a reopen reproduces, so every arm of
/// every read family must hand that code on. Run against each transport through one shared set of
/// test bodies: a transport implements <see cref="TerminalFaultAsync"/> by opening the named arm
/// against a participant that answers with the given fault, and reports the one terminal
/// <c>StreamError</c> it surfaced.
/// </summary>
public abstract class StreamFaultErrorIdParityTests
{
    protected abstract Task<ObservedStreamFault> TerminalFaultAsync(StreamFaultArm arm, ParticipantFault fault);

    protected static Task<ObservedStreamFault> TerminalFaultOfAsync<T>(IAsyncEnumerable<ContractStreamEvent<T>> stream)
        where T : ITemplate, IDamlRecord<T> =>
        SoleEventAsync(stream, static e => e is ContractStreamEvent<T>.StreamError error
            ? new ObservedStreamFault(error.Status, error.Category, error.ErrorId)
            : null);

    protected static Task<ObservedStreamFault> TerminalFaultOfAsync<TInterface, TView>(
        IAsyncEnumerable<InterfaceStreamEvent<TInterface, TView>> stream)
        where TInterface : IDamlInterface, IHasView<TView>
        where TView : IDamlRecord<TView> =>
        SoleEventAsync(stream, static e => e is InterfaceStreamEvent<TInterface, TView>.StreamError error
            ? new ObservedStreamFault(error.Status, error.Category, error.ErrorId)
            : null);

    protected static Task<ObservedStreamFault> TerminalFaultOfAsync<T>(IAsyncEnumerable<AcsSnapshotEntry<T>> stream)
        where T : ITemplate, IDamlRecord<T> =>
        SoleEventAsync(stream, static e => e is AcsSnapshotEntry<T>.StreamError error
            ? new ObservedStreamFault(error.Status, error.Category, error.ErrorId)
            : null);

    protected static Task<ObservedStreamFault> TerminalFaultOfAsync<TInterface, TView>(
        IAsyncEnumerable<InterfaceAcsSnapshotEntry<TInterface, TView>> stream)
        where TInterface : IDamlInterface, IHasView<TView>
        where TView : IDamlRecord<TView> =>
        SoleEventAsync(stream, static e => e is InterfaceAcsSnapshotEntry<TInterface, TView>.StreamError error
            ? new ObservedStreamFault(error.Status, error.Category, error.ErrorId)
            : null);

    protected static Task<ObservedStreamFault> TerminalFaultOfAsync(IAsyncEnumerable<CompletionStreamEvent> stream) =>
        SoleEventAsync(stream, static e => e is CompletionStreamEvent.StreamError error
            ? new ObservedStreamFault(error.Status, error.Category, error.ErrorId)
            : null);

    private static async Task<ObservedStreamFault> SoleEventAsync<TEvent>(
        IAsyncEnumerable<TEvent> stream, Func<TEvent, ObservedStreamFault?> asFault)
    {
        var events = new List<TEvent>();
        await foreach (var streamEvent in stream)
        {
            events.Add(streamEvent);
        }

        var sole = events.Should().ContainSingle().Subject;
        return asFault(sole) ?? throw new Xunit.Sdk.XunitException(
            $"the one event the stream yielded is a {sole!.GetType().Name}, not a StreamError");
    }

    public static TheoryData<StreamFaultArm> Arms() => new(Enum.GetValues<StreamFaultArm>());

    [Theory]
    [MemberData(nameof(Arms))]
    public async Task StreamError_tells_two_faults_of_one_status_and_category_apart_by_ErrorId(StreamFaultArm arm)
    {
        var staleStream = await TerminalFaultAsync(arm, ParticipantFault.StaleStreamAuthorization);
        var backpressure = await TerminalFaultAsync(arm, ParticipantFault.ParticipantBackpressure);

        backpressure.Status.Should().Be(staleStream.Status);
        staleStream.Category.Should().Be(DamlErrorCategory.ContentionOnSharedResources)
            .And.Be(backpressure.Category);
        staleStream.ErrorId.Should().Be("STALE_STREAM_AUTHORIZATION");
        backpressure.ErrorId.Should().Be(
            "PARTICIPANT_BACKPRESSURE",
            "status and category are identical here, so only the error code says which fault arrived");
    }

    [Theory]
    [MemberData(nameof(Arms))]
    public async Task StreamError_leaves_ErrorId_null_when_the_fault_carries_no_structured_error(StreamFaultArm arm)
    {
        var fault = await TerminalFaultAsync(arm, ParticipantFault.WithoutStructuredError);

        fault.ErrorId.Should().BeNull(
            "a failure the participant attached no structured error to has no code to hand on, and none is invented");
    }
}
