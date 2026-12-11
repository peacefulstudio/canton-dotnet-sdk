// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Abstractions;
using Daml.Runtime.Contracts;

namespace Canton.Ledger.Kernel.Wire;

internal static class CompletionByHashAssembly
{
    internal static CompletionByHashResult Assemble(
        CompletionStreamEvent? acceptedSlot,
        IEnumerable<CompletionStreamEvent> rejectedSlots)
    {
        var accepted = acceptedSlot switch
        {
            null => null,
            CompletionStreamEvent.CommandAccepted verdict => verdict,
            _ => throw MalformedResponse.WithDetail("the accepted completion of a completion-by-hash answer carries a rejection status."),
        };

        var rejected = rejectedSlots
            .Select(slot => slot as CompletionStreamEvent.CommandRejected
                ?? throw MalformedResponse.WithDetail("a rejected completion of a completion-by-hash answer carries an accepted status."))
            .ToArray();

        if (accepted is null && rejected.Length == 0)
        {
            throw MalformedResponse.WithDetail("a completion-by-hash answer carries neither an accepted nor a rejected completion.");
        }

        return new CompletionByHashResult(accepted, EquatableArray.Create(rejected));
    }
}
