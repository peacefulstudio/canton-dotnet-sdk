// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using Canton.Ledger.Abstractions;

namespace Canton.Ledger.Kernel.Wire;

internal static class ResponseTooLarge
{
    internal static ResponseTooLargeException Body(string optionName, long configuredBytes) =>
        new($"The response body is larger than the configured {optionName} of {Bytes(configuredBytes)} bytes.");

    internal static ResponseTooLargeException Message(string optionName, long configuredBytes, Exception refusal) =>
        new($"The response message is larger than the configured {optionName} of {Bytes(configuredBytes)} bytes.", refusal);

    internal static ResponseTooLargeException Listing(string operation, string optionName, long configuredBytes) =>
        new($"The pages of {operation} are larger together than the configured {optionName} of {Bytes(configuredBytes)} bytes.");

    private static string Bytes(long count) => count.ToString(CultureInfo.InvariantCulture);
}
