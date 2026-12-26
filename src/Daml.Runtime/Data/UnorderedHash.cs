// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Daml.Runtime.Data;

internal static class UnorderedHash
{
    internal static int Add(int accumulator, int elementHash) =>
        unchecked(accumulator + HashCode.Combine(elementHash));
}
