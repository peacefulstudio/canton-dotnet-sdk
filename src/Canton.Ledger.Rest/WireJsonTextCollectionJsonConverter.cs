// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Canton.Ledger.Rest.Client;

/// <summary>
/// Adapts a collection the proto-derived specification declares as strings, each the JSON text of an
/// object, to the array of JSON objects the Canton JSON Ledger API serves. Reading yields the JSON text
/// of each object element and tolerates a string element as the text it carries; writing emits each
/// element that is the text of a JSON object as that object, and any other element as a string.
/// <para>
/// This converter is attached to individual properties through <see cref="WireJsonTextSites.UseWireEncoding"/>
/// and must never be registered globally: it would turn every string collection on the wire into
/// objects.
/// </para>
/// </summary>
/// <remarks>
/// Bridges <c>GetJwksResponse.keys</c>, which the proto types as <c>repeated string</c> (each a compact
/// JSON-serialised JWK) and the JSON route answers with JWK objects, so a client generated from the proto
/// shape throws on any answer that carries keys.
/// </remarks>
internal sealed class WireJsonTextCollectionJsonConverter : JsonConverter<ICollection<string>>
{
    internal static readonly WireJsonTextCollectionJsonConverter Instance = new();

    /// <inheritdoc />
    public override ICollection<string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        try
        {
            return reader.TokenType switch
            {
                JsonTokenType.Null => null,
                JsonTokenType.StartArray => ReadElements(ref reader),
                _ => throw Malformed($"a JSON {reader.TokenType} token"),
            };
        }
        catch (Exception failure) when (failure is not JsonException)
        {
            throw Malformed("a value that could not be read", failure);
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, ICollection<string>? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartArray();
        foreach (var element in value)
        {
            WriteElement(writer, element);
        }

        writer.WriteEndArray();
    }

    private static List<string> ReadElements(ref Utf8JsonReader reader)
    {
        var elements = new List<string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            elements.Add(reader.TokenType switch
            {
                JsonTokenType.StartObject => JsonElement.ParseValue(ref reader).GetRawText(),
                JsonTokenType.String => reader.GetString()!,
                _ => throw Malformed($"a JSON {reader.TokenType} element"),
            });
        }

        return elements;
    }

    private static void WriteElement(Utf8JsonWriter writer, string element)
    {
        if (!TryParseObject(element, out var document))
        {
            writer.WriteStringValue(element);
            return;
        }

        using (document)
        {
            document.RootElement.WriteTo(writer);
        }
    }

    private static bool TryParseObject(string text, out JsonDocument document)
    {
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            document = null!;
            return false;
        }

        if (document.RootElement.ValueKind == JsonValueKind.Object) return true;

        document.Dispose();
        return false;
    }

    private static JsonException Malformed(string detail, Exception? cause = null) =>
        new($"Expected an array of JSON objects or strings, but found {detail}.", cause);
}
