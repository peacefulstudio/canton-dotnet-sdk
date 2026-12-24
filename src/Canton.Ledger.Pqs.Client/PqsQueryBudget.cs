// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Abstractions;

namespace Canton.Ledger.Pqs.Client;

internal sealed class PqsQueryBudget
{
    internal const int Characters = 64 * 1024 * 1024;

    private readonly int _characters;

    internal PqsQueryBudget(int characters)
    {
        _characters = characters;
        Remaining = characters;
    }

    internal int Remaining { get; private set; }

    internal void Spend(int characters) => Remaining -= characters;

    internal ResponseTooLargeException Crossed() =>
        new($"The result of this PQS query is larger than {_characters} characters, the most one query may read. "
            + "Read it in pages with PqsPage.");
}
