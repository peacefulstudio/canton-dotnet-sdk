// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Runtime.Contracts;

namespace Canton.Ledger.Abstractions;

/// <summary>
/// What the participant recorded for one prepared transaction, as returned by
/// <c>ICantonLedgerClient.GetCompletionByHashAsync</c>: the accepted completion, if any, and the
/// recent rejected completions.
/// </summary>
/// <remarks>
/// Both parts are projected the way <see cref="CompletionStreamEvent"/> projects a completion off the
/// stream, so the verdict is the type: <see cref="CompletionStreamEvent.CommandAccepted"/> carries the
/// update id, <see cref="CompletionStreamEvent.CommandRejected"/> the rejection status. A participant
/// answers a hash with neither as <c>COMPLETION_NOT_FOUND</c>, so a result returned by a client holds at
/// least one of the two.
/// </remarks>
/// <param name="Accepted">The accepted completion, or <see langword="null"/> when the transaction was never
/// accepted. At most one exists per hash.</param>
/// <param name="LastRejected">The recent rejected completions, in descending offset order. The participant
/// may truncate the list when there are many; correlate one with a submission through
/// <see cref="Completion.SubmissionId"/>. Empty when none was rejected.</param>
public sealed record CompletionByHashResult(
    CompletionStreamEvent.CommandAccepted? Accepted,
    EquatableArray<CompletionStreamEvent.CommandRejected> LastRejected);
