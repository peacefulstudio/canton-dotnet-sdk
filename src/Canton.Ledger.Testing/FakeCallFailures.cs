// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;

namespace Canton.Ledger.Testing;

internal sealed class FakeCallFailures(Func<FakeCall, Exception?>? failureFor)
{
    private readonly ConcurrentDictionary<string, int> _callNumbers = new(StringComparer.Ordinal);

    internal Exception? For(string member, object?[] arguments) =>
        failureFor?.Invoke(new FakeCall(
            member,
            _callNumbers.AddOrUpdate(member, 1, static (_, calls) => calls + 1),
            Array.AsReadOnly(arguments)));
}
