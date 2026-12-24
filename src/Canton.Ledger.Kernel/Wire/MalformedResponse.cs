// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using System.Text.Json;
using Canton.Ledger.Abstractions;
using Daml.Runtime.Data;

namespace Canton.Ledger.Kernel.Wire;

internal static class MalformedResponse
{
    internal static MalformedResponseException MissingRequiredField(string detail) =>
        new($"{detail}, though the Ledger API marks the field as required.");

    internal static string RequireContractId(string? wireContractId, string eventDescription) =>
        string.IsNullOrWhiteSpace(wireContractId)
            ? throw MissingRequiredField($"{eventDescription} has no contract_id")
            : wireContractId;

    internal static string RequireNonBlank(string? value, string description) =>
        string.IsNullOrWhiteSpace(value)
            ? throw MissingRequiredField($"{description} is blank")
            : value;

    internal static int RequireNonNegative(int value, string description) =>
        value < 0
            ? throw WithDetail(
                $"{description} is {value.ToString(CultureInfo.InvariantCulture)}, "
                + "though the Ledger API requires a non-negative integer.")
            : value;

    internal static int? RequireNonNegative(int? value, string description) =>
        value is { } present ? RequireNonNegative(present, description) : null;

    internal static Identifier RequireIdentifier(string? packageId, string? moduleName, string? entityName) =>
        new(
            RequireNonBlankComponent(packageId, "package id"),
            RequireNonBlankComponent(moduleName, "module name"),
            RequireNonBlankComponent(entityName, "entity name"));

    private static string RequireNonBlankComponent(string? value, string component) =>
        string.IsNullOrWhiteSpace(value)
            ? throw MissingRequiredField($"an identifier has a blank {component}")
            : value;

    internal static MalformedResponseException WithDetail(string detail) =>
        new(detail);

    internal static MalformedResponseException WithDetail(string detail, Exception innerException) =>
        new(detail, innerException);

    internal static bool IsWireDecodeFailure(Exception exception) =>
        exception is FormatException or MalformedTransactionTreeException or MalformedResponseException or PreparedHashMismatchException;

    internal static TDecoded Decoding<TWire, TDecoded>(TWire wire, Func<TWire, TDecoded> decode)
    {
        try
        {
            return decode(wire);
        }
        catch (Exception undecodable) when (IsForeignValidationFailure(undecodable))
        {
            throw WithDetail(undecodable.Message, undecodable);
        }
    }

    internal static MalformedResponseException CouldNotDecodeTransaction(
        string lookupDescription, Exception decodeFailure) =>
        new($"the transaction at {lookupDescription} could not be decoded: {DetailOf(decodeFailure)}", decodeFailure);

    private static bool IsForeignValidationFailure(Exception exception) =>
        exception is ArgumentException or InvalidOperationException or InvalidCastException or NotSupportedException or JsonException
        && !IsWireDecodeFailure(exception)
        && exception is not ResponseTooLargeException;

    private static string DetailOf(Exception decodeFailure) =>
        decodeFailure is MalformedResponseException malformed ? malformed.Detail : decodeFailure.Message;
}
