// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using Refit;

namespace Splice.Api.Token.Registry.Client;

internal static class EmptySuccessBodyGuard
{
    internal static Func<HttpResponseMessage, ValueTask<Exception?>> ExceptionFactory(RefitSettings settings)
    {
        var statusFailures = new DefaultApiExceptionFactory(settings);
        return async response =>
        {
            var request = response.RequestMessage;
            if (!response.IsSuccessStatusCode || request is null
                || !request.Options.TryGetValue(EmptySuccessBodyHandler.CarriesNoJsonValue, out var carriesNoJsonValue)
                || !carriesNoJsonValue)
                return await statusFailures.CreateAsync(response).ConfigureAwait(false);
            var message =
                $"The registry answered {(int)response.StatusCode} with no JSON value (an empty body or a literal null) where the operation returns a response object.";
            return new EmptySuccessBodyException(
                message,
                request,
                request.Method,
                null,
                response.StatusCode,
                response.ReasonPhrase,
                response.Headers,
                settings,
                new JsonException(message));
        };
    }
}
