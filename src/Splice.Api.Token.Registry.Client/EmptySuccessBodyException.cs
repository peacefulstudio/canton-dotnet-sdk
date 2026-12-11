// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Net.Http.Headers;
using Refit;

namespace Splice.Api.Token.Registry.Client;

internal sealed class EmptySuccessBodyException(
    string message,
    HttpRequestMessage request,
    HttpMethod method,
    string? content,
    HttpStatusCode statusCode,
    string? reasonPhrase,
    HttpResponseHeaders headers,
    RefitSettings settings,
    Exception innerException)
    : ApiException(message, request, method, content, statusCode, reasonPhrase, headers, settings, innerException);
