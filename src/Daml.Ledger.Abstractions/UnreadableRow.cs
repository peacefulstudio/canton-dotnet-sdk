// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Runtime;
using Daml.Runtime.Data;
using Daml.Runtime.Streams;

namespace Daml.Ledger.Abstractions;

/// <summary>
/// A snapshot row the projector could not classify, returned instead of thrown under
/// <see cref="UnreadableRows.Return"/>.
/// </summary>
/// <param name="Kind">Why the row could not be projected.</param>
/// <param name="RawKind">
/// The transport's raw descriptor of the row; set only when <paramref name="Kind"/> is
/// <see cref="UnclassifiedKind.Unknown"/>, <c>null</c> otherwise.
/// </param>
/// <param name="Offset">The offset the row was reported at, or <c>null</c> when the transport reported none.</param>
public sealed record UnreadableRow(UnclassifiedKind Kind, string? RawKind, LedgerOffset? Offset)
{
    /// <summary>
    /// The id of the contract the row stands for, as the transport reported it, so a caller can
    /// log it, leave it out of input selection or read it untyped; <c>null</c> when the row named
    /// no contract — an entry carrying no created event, for instance.
    /// </summary>
    public string? ContractId { get; init; }

    /// <summary>
    /// The template of the contract the row stands for, as the transport reported it — on an
    /// interface query the implementing template, not the interface; <c>null</c> when the row
    /// named none.
    /// </summary>
    public Identifier? TemplateId { get; init; }
}
