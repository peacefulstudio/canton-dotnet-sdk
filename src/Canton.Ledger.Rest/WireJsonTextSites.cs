// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Frozen;
using System.Text.Json.Serialization.Metadata;
using Canton.Ledger.Rest.Client.Raw;

namespace Canton.Ledger.Rest.Client;

/// <summary>
/// The transport properties the Canton JSON Ledger API serves as an array of JSON objects where our
/// specification declares a collection of strings holding each object's JSON text. Every entry is an
/// <c>ICollection&lt;string&gt;</c> property on a named wire type, which is what keeps
/// <see cref="WireJsonTextCollectionJsonConverter"/> away from every other string collection.
/// </summary>
/// <remarks>
/// Each entry bridges a field whose JSON API wire encoding differs from the proto3 JSON our
/// proto-derived specification describes. Every entry here is one row of the compat overlay.
/// </remarks>
internal static class WireJsonTextSites
{
    internal static readonly FrozenDictionary<Type, FrozenSet<string>> ByOwner =
        new Dictionary<Type, string[]>
        {
            [typeof(GetJwksResponse)] = ["keys"],
        }.ToFrozenDictionary(entry => entry.Key, entry => entry.Value.ToFrozenSet());

    /// <summary>
    /// Attaches <see cref="WireJsonTextCollectionJsonConverter"/> to the properties named in
    /// <see cref="ByOwner"/>, leaving every other property of every type untouched.
    /// </summary>
    internal static void UseWireEncoding(JsonTypeInfo typeInfo)
    {
        if (!ByOwner.TryGetValue(typeInfo.Type, out var jsonNames)) return;

        foreach (var property in typeInfo.Properties)
        {
            if (jsonNames.Contains(property.Name))
                property.CustomConverter = WireJsonTextCollectionJsonConverter.Instance;
        }
    }
}
