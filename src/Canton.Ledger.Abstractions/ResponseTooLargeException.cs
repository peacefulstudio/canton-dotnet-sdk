// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Canton.Ledger.Abstractions;

/// <summary>
/// The client refused an answer larger than its cap. The ledger clients raise it as the
/// <see cref="Exception.InnerException"/> of a <c>LedgerOperationException</c> whose <c>Status</c> is
/// <c>UndecodableBody</c> on every ledger call: for a JSON Ledger API response over
/// <c>MaxResponseBodyBytes</c>, a gRPC message over <c>MaxMessageSize</c>, and a paginated
/// administrative listing over its budget. A stream reports it as the source of a terminal
/// <c>StreamError</c> with the same <c>Status</c>.
/// </summary>
/// <remarks>
/// The answer was not read whole, so nothing in it reached the caller. Catch the
/// <c>LedgerOperationException</c> and test its <c>InnerException</c> for this type to tell an answer that
/// was too large from one that could not be decoded.
/// </remarks>
public sealed class ResponseTooLargeException : InvalidOperationException
{
    /// <summary>Creates an exception saying which answer was refused and against which cap.</summary>
    /// <param name="message">What was refused, phrased as a sentence.</param>
    public ResponseTooLargeException(string message)
        : base(message)
    {
    }

    /// <summary>Creates an exception saying which answer was refused and against which cap.</summary>
    /// <param name="message">What was refused, phrased as a sentence.</param>
    /// <param name="innerException">The failure the refusal was read from.</param>
    public ResponseTooLargeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
