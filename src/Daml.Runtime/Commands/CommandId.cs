// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json.Serialization;
using Daml.Runtime.Serialization;

namespace Daml.Runtime.Commands;

/// <summary>
/// Deduplication identifier carried on a <see cref="CommandsSubmission"/> and projected
/// onto the Ledger API <c>command_id</c> field.
/// </summary>
/// <remarks>
/// <para>
/// Conversions to and from <see cref="string"/> are both explicit, so a command id can
/// never be silently mistaken for an arbitrary string (or vice versa) — in particular it
/// cannot be transposed with a <see cref="WorkflowId"/> at a call site; use
/// <see cref="Value"/> or <see cref="ToString"/> for logging and interpolation.
/// </para>
/// <para>
/// <c>default(CommandId)</c> is never a valid representation of an absent id — it throws
/// on any access to <see cref="Value"/>, as does the explicit conversion to
/// <see cref="string"/>; project an optional wire field through <see cref="FromWire"/>,
/// which returns <see langword="null"/> for an absent value.
/// </para>
/// <para>
/// Only null, empty and whitespace-only ids are rejected here. The Ledger API requires a valid
/// <c>LedgerString</c> (a bounded length and a restricted character set), and the participant
/// owns that check: an id outside it is accepted by this type and refused when it is submitted.
/// </para>
/// </remarks>
[JsonConverter(typeof(CommandIdJsonConverter))]
public readonly record struct CommandId
{
    private readonly string? _value;

    /// <summary>The verbatim command id string.</summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when accessed on a default-initialized value.
    /// </exception>
    public string Value =>
        _value ?? throw new InvalidOperationException("Cannot access Value of a default (uninitialized) CommandId.");

    /// <summary>Constructs a <see cref="CommandId"/> from a non-empty string.</summary>
    /// <param name="value">The command id; stored verbatim (non-null, non-whitespace).</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="value"/> is null, empty, or whitespace.</exception>
    public CommandId(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, nameof(value));
        _value = value;
    }

    /// <summary>Extracts the command id; explicit so it is never silently used as arbitrary text.</summary>
    public static explicit operator string(CommandId id) =>
        id._value ?? throw new InvalidOperationException("Cannot convert a default (uninitialized) CommandId to string.");

    /// <summary>Parses a command id; explicit so arbitrary strings never silently become command ids.</summary>
    public static explicit operator CommandId(string value) => new(value);

    /// <summary>
    /// Projects an optional wire field: <see langword="null"/> when
    /// <paramref name="value"/> is null, empty, or whitespace; a constructed
    /// <see cref="CommandId"/> otherwise.
    /// </summary>
    /// <remarks>
    /// The supported projection for an optional wire field — it never produces a default
    /// instance, so the absent case is observable as <see langword="null"/> rather than
    /// as a value that throws on <see cref="Value"/>.
    /// </remarks>
    /// <param name="value">The optional wire value.</param>
    public static CommandId? FromWire(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : new CommandId(value);

    /// <remarks>
    /// Returns a sentinel — not a throw — for <c>default(CommandId)</c>: logging
    /// frameworks may invoke <c>ToString</c> on a captured value during exception
    /// handling, and a throw here would mask the original exception.
    /// </remarks>
    public override string ToString() => _value ?? "<uninitialized CommandId>";
}

/// <summary>
/// System.Text.Json converter for <see cref="CommandId"/>. Serializes as a plain JSON string
/// so the id round-trips through the JSON Ledger API payloads that encode
/// <c>command_id</c> as a raw string, rather than reading back as a value whose
/// <see cref="CommandId.Value"/> throws where it is used.
/// </summary>
internal sealed class CommandIdJsonConverter : OpaqueStringIdJsonConverter<CommandId>
{
    /// <inheritdoc/>
    protected override CommandId Parse(string id) => new(id);

    /// <inheritdoc/>
    protected override string Format(CommandId value) => value.Value;
}
