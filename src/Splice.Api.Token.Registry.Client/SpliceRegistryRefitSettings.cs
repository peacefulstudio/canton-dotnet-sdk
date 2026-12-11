// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Refit;

namespace Splice.Api.Token.Registry.Client;

/// <summary>
/// The <see cref="RefitSettings"/> every Token Standard registry interface is built with. The
/// generated contracts name their JSON properties themselves, so the settings only add the one
/// rule the registry API depends on: an unset optional field is omitted from the request body
/// rather than sent as <c>null</c>.
/// </summary>
public static class SpliceRegistryRefitSettings
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };

    /// <summary>
    /// Creates the <see cref="RefitSettings"/> to build a registry interface with when the
    /// dependency injection registration is not used, for example
    /// <c>RestService.ForGenerated&lt;IAllocationV2Api&gt;(httpClient, SpliceRegistryRefitSettings.Create())</c>.
    /// An interface built this way over an <see cref="HttpClient"/> of one's own does not check
    /// for an empty or literal <c>null</c> success body: Refit returns <see langword="null"/> for
    /// one. The client <c>AddSpliceTokenRegistryClients</c> registers does check, and fails such a
    /// response with a <see cref="ApiException"/> carrying its status.
    /// </summary>
    public static RefitSettings Create()
    {
        var settings = new RefitSettings
        {
            ContentSerializer = new SystemTextJsonContentSerializer(SerializerOptions),
        };
        settings.ExceptionFactory = EmptySuccessBodyGuard.ExceptionFactory(settings);
        return settings;
    }
}
