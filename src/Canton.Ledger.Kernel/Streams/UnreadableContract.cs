// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Runtime.Data;

namespace Canton.Ledger.Kernel.Streams;

/// <summary>
/// The contract an <c>Unclassified</c> event stands for, as the wire named it: its contract id and
/// template id, either of which the wire may have left out. <see cref="None"/> is the event that
/// named no contract at all.
/// </summary>
internal readonly record struct UnreadableContract(string? ContractId, Identifier? TemplateId)
{
    public static UnreadableContract None => default;

    public static UnreadableContract Named(string? wireContractId, Identifier? templateId) =>
        new(string.IsNullOrWhiteSpace(wireContractId) ? null : wireContractId, templateId);
}
