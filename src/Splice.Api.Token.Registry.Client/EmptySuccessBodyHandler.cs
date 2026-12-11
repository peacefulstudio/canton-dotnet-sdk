// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Text;

namespace Splice.Api.Token.Registry.Client;

internal sealed class EmptySuccessBodyHandler : DelegatingHandler
{
    internal static readonly HttpRequestOptionsKey<bool> CarriesNoJsonValue = new("Splice.Api.Token.Registry.Client.CarriesNoJsonValue");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        try
        {
            if (response.IsSuccessStatusCode && !await CarriesJsonValueAsync(response.Content, cancellationToken).ConfigureAwait(false))
                request.Options.Set(CarriesNoJsonValue, true);
            return response;
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    private static async Task<bool> CarriesJsonValueAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await content.LoadIntoBufferAsync(ResponseBodyLimitHandler.MaxResponseBodyBytes, cancellationToken).ConfigureAwait(false);
        var buffered = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var reader = new StreamReader(buffered, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
            var body = (await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false)).Trim(' ', '\t', '\r', '\n');
            return body.Length > 0 && body != "null";
        }
        finally
        {
            buffered.Position = 0;
        }
    }
}
