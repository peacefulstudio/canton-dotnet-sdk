// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Canton.Ledger.Kernel.Wire;

namespace Canton.Ledger.Rest.Client;

internal static class ResponseBodyCap
{
    public static bool IsCharsetRefusal(InvalidOperationException failure) => failure.InnerException is ArgumentException;

    public static Exception CharsetRefusal(HttpContent content, InvalidOperationException failure) =>
        MalformedResponse.WithDetail(
            content.Headers.ContentType?.CharSet is { } charset
                ? $"The response declares the character set '{charset}', which this runtime does not know."
                : failure.Message,
            failure);

    public static async Task<CappedBody> CapAsync(
        HttpContent content, long maxBytes, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > maxBytes)
        {
            throw ResponseTooLarge.Body(nameof(RestLedgerClientOptions.MaxResponseBodyBytes), maxBytes);
        }

        var source = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var capped = new CappedReadStream(source, maxBytes);
        return new CappedBody(
            new StreamContent(capped) { Headers = { ContentType = content.Headers.ContentType } },
            capped);
    }

    public static async Task<byte[]> ReadBytesAsync(
        HttpContent content, long maxBytes, CancellationToken cancellationToken)
    {
        using var capped = await CapAsync(content, maxBytes, cancellationToken).ConfigureAwait(false);
        return await capped.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async Task<string> ReadTextAsync(
        HttpContent content, long maxBytes, CancellationToken cancellationToken)
    {
        using var capped = await CapAsync(content, maxBytes, cancellationToken).ConfigureAwait(false);
        return await capped.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }
}

internal sealed class CappedBody(HttpContent content, CappedReadStream stream) : IDisposable
{
    public HttpContent Content => content;

    public long BytesRead => stream.BytesRead;

    public void Dispose() => content.Dispose();
}
