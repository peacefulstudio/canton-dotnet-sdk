// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Canton.Ledger.Rest.Client;

internal static class RestPathSegment
{
    internal static bool IsDotSegment(string identifier) => identifier is "." or "..";

    internal static string Of(string identifier, string parameterName) =>
        IsDotSegment(identifier)
            ? throw new ArgumentException(
                $"The identifier '{identifier}' cannot be addressed over the JSON Ledger API: an HTTP path segment of '.' or '..' " +
                "is collapsed before it reaches the participant and would select another route. Use the gRPC client for this identifier.",
                parameterName)
            : Uri.EscapeDataString(identifier);
}
