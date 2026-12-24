// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

namespace Canton.Ledger.Rest.Client;

internal sealed class StreamWindowIdleTimeoutCapValidator(IOptions<RestLedgerClientOptions> ledgerOptions)
    : IValidateOptions<HttpClientFactoryOptions>
{
    public ValidateOptionsResult Validate(string? name, HttpClientFactoryOptions options)
    {
        if (name != ServiceCollectionExtensions.HttpClientName)
            return ValidateOptionsResult.Skip;

        var idleTimeout = ledgerOptions.Value.StreamWindowIdleTimeout;
        var cap = TimeoutOfNamedClient(options);
        if (cap == Timeout.InfiniteTimeSpan || idleTimeout < cap)
            return ValidateOptionsResult.Success;

        return ValidateOptionsResult.Fail(
            $"{nameof(RestLedgerClientOptions)}.{nameof(RestLedgerClientOptions.StreamWindowIdleTimeout)} is {idleTimeout}, "
            + $"not below the {cap} {nameof(HttpClient.Timeout)} of the HttpClient named '{name}', "
            + "which ends every window before the participant answers it. "
            + $"Set {nameof(RestLedgerClientOptions.StreamWindowIdleTimeout)} below that {nameof(HttpClient.Timeout)}, or raise that HttpClient's {nameof(HttpClient.Timeout)} above it.");
    }

    private static TimeSpan TimeoutOfNamedClient(HttpClientFactoryOptions options)
    {
        using var probe = new HttpClient();
        foreach (var configure in options.HttpClientActions)
        {
            configure(probe);
        }

        return probe.Timeout;
    }
}
