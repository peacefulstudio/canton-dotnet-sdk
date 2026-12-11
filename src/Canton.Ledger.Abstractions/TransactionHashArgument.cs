// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Canton.Ledger.Abstractions;

internal static class TransactionHashArgument
{
    public static void ThrowIfEmpty(ReadOnlyMemory<byte> transactionHash, string parameterName)
    {
        if (transactionHash.IsEmpty)
        {
            throw new ArgumentException("The transaction hash must not be empty.", parameterName);
        }
    }
}
