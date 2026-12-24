// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Buffers;
using System.Data.Common;
using System.Text;
using System.Text.Json;
using Daml.Runtime.Serialization;

namespace Canton.Ledger.Pqs.Client;

internal static class BoundedPayloadReader
{
    private const int ChunkCharacters = 8192;

    internal static Task<string> ReadContractIdAsync(
        DbDataReader reader,
        int ordinal,
        PqsQueryBudget budget,
        CancellationToken cancellationToken) =>
        ReadAsync(reader, ordinal, rowLimit: null, budget, cancellationToken);

    internal static Task<string> ReadPayloadAsync(
        DbDataReader reader,
        int ordinal,
        PqsQueryBudget budget,
        CancellationToken cancellationToken) =>
        ReadAsync(reader, ordinal, DamlJsonDeserializationLimits.Default.MaxInputCharacters, budget, cancellationToken);

    private static async Task<string> ReadAsync(
        DbDataReader reader,
        int ordinal,
        int? rowLimit,
        PqsQueryBudget budget,
        CancellationToken cancellationToken)
    {
        var rowLimitDecides = rowLimit is { } limit && limit <= budget.Remaining;
        var maxCharacters = rowLimitDecides ? rowLimit!.Value : budget.Remaining;
        var text = reader.GetTextReader(ordinal);
        using (text)
        {
            var chunk = ArrayPool<char>.Shared.Rent(ChunkCharacters);
            try
            {
                var value = new StringBuilder();
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var wanted = (int)Math.Min(chunk.Length, (long)maxCharacters + 1 - value.Length);
                    var read = await text.ReadAsync(chunk.AsMemory(0, wanted), cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                    {
                        budget.Spend(value.Length);
                        return value.ToString();
                    }

                    value.Append(chunk, 0, read);
                    if (value.Length > maxCharacters)
                    {
                        throw rowLimitDecides
                            ? new JsonException(
                                $"JSON input exceeds the maximum supported JSON input size of {maxCharacters} characters")
                            : budget.Crossed();
                    }
                }
            }
            finally
            {
                ArrayPool<char>.Shared.Return(chunk);
            }
        }
    }
}
