// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Canton.Ledger.Kernel.Wire;

internal sealed class ListingBudget(string operation, string optionName, long budgetBytes)
{
    private const int MostPages = 10_000;

    private readonly HashSet<string> _tokensSeen = new(StringComparer.Ordinal);
    private long _bytesReceived;
    private int _pagesReceived;

    internal void Receive(long pageBytes, string nextPageToken)
    {
        _pagesReceived++;
        _bytesReceived += pageBytes;

        if (_bytesReceived > budgetBytes)
        {
            throw ResponseTooLarge.Listing(operation, optionName, budgetBytes);
        }

        if (nextPageToken.Length == 0)
        {
            return;
        }

        if (!_tokensSeen.Add(nextPageToken))
        {
            throw MalformedResponse.WithDetail(
                $"{operation} pagination is not progressing: the server returned a page token of "
                + $"{nextPageToken.Length} characters that was already used earlier in this call.");
        }

        if (_pagesReceived >= MostPages)
        {
            throw MalformedResponse.WithDetail(
                $"{operation} pagination did not complete after {MostPages} pages; "
                + "aborting instead of following an unbounded page-token stream.");
        }
    }
}
