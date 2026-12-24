// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using Canton.Ledger.Kernel.Wire;
using Daml.Runtime;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using RuntimeIdentifier = Daml.Runtime.Data.Identifier;
using WireArchivedEvent = Canton.Ledger.Rest.Client.Raw.ArchivedEvent;
using WireCreatedEvent = Canton.Ledger.Rest.Client.Raw.CreatedEvent;
using WireExercisedEvent = Canton.Ledger.Rest.Client.Raw.ExercisedEvent;
using WireIdentifier = Canton.Ledger.Rest.Client.Raw.Identifier;
using WireUnassignedEvent = Canton.Ledger.Rest.Client.Raw.UnassignedEvent;

namespace Canton.Ledger.Rest.Client;

internal static class RestWireConversions
{
    public static EquatableArray<Party> ToPartyList(IEnumerable<string>? wireParties) =>
        MalformedResponse.Decoding(wireParties, ToParties);

    public static Party ToParty(string? wireParty) =>
        MalformedResponse.Decoding(wireParty, party => new Party(party!));

    public static SynchronizerId ToSynchronizerId(string? wireSynchronizerId) =>
        MalformedResponse.Decoding(wireSynchronizerId, synchronizerId => new SynchronizerId(synchronizerId!));

    private static EquatableArray<Party> ToParties(IEnumerable<string>? wireParties)
    {
        if (wireParties is null) return [];
        var result = new List<Party>();
        foreach (var party in wireParties)
        {
            result.Add((Party)party);
        }
        return EquatableArray.Create(result);
    }

    public static RuntimeIdentifier ToRuntimeIdentifier(WireIdentifier identifier) =>
        MalformedResponse.RequireIdentifier(identifier.PackageId, identifier.ModuleName, identifier.EntityName);

    public static RuntimeIdentifier ToUnvalidatedIdentifier(WireIdentifier identifier) =>
        new(identifier.PackageId, identifier.ModuleName, identifier.EntityName);

    public static void RequireNonBlankIdentifiers(WireCreatedEvent created)
    {
        RequireNonBlank(created.TemplateId);
        RequireNonBlank(created.InterfaceViews?.Select(view => view?.InterfaceId));
    }

    public static void RequireNonBlankIdentifiers(WireArchivedEvent archived)
    {
        RequireNonBlank(archived.TemplateId);
        RequireNonBlank(archived.ImplementedInterfaces);
    }

    public static void RequireNonBlankIdentifiers(WireExercisedEvent exercised)
    {
        RequireNonBlank(exercised.TemplateId);
        RequireNonBlank(exercised.InterfaceId);
        RequireNonBlank(exercised.ImplementedInterfaces);
    }

    public static void RequireNonBlankIdentifiers(WireUnassignedEvent unassigned) =>
        RequireNonBlank(unassigned.TemplateId);

    private static void RequireNonBlank(IEnumerable<WireIdentifier?>? identifiers)
    {
        foreach (var identifier in identifiers ?? [])
        {
            RequireNonBlank(identifier);
        }
    }

    private static void RequireNonBlank(WireIdentifier? identifier)
    {
        if (identifier is not null)
        {
            _ = ToRuntimeIdentifier(identifier);
        }
    }

    public static WireIdentifier ToPackageNameReference(DamlTypeDescriptor descriptor)
    {
        var referenced = descriptor.Identifier.WithPackageNameReference(descriptor.PackageName);
        return new WireIdentifier
        {
            PackageId = referenced.PackageId,
            ModuleName = referenced.ModuleName,
            EntityName = referenced.EntityName,
        };
    }

    internal static string? ToKeyHash(string? contractKeyHash) =>
        string.IsNullOrEmpty(contractKeyHash) ? null : contractKeyHash;

    public static long ParseOffset(string? wireOffset) => ParseNonNegativeInt64(wireOffset, "offset");

    public static long ParseReassignmentCounter(string? wireCounter) =>
        ulong.TryParse(wireCounter, NumberStyles.None, CultureInfo.InvariantCulture, out var counter)
            ? WireValues.ReassignmentCounter(counter)
            : throw new FormatException($"Cannot parse wire reassignment counter '{wireCounter}' as a non-negative integer.");

    public static long ParsePaidTrafficCost(string? wireCost) =>
        ParseNonNegativeInt64(wireCost, "paid traffic cost");

    public static long? ToPaidTrafficCost(string? wireCost) =>
        string.IsNullOrEmpty(wireCost) ? null : ParsePaidTrafficCost(wireCost);

    public static bool TryParseOffset(string? wireOffset, out long offset) =>
        long.TryParse(wireOffset, NumberStyles.None, CultureInfo.InvariantCulture, out offset);

    private static long ParseNonNegativeInt64(string? wireValue, string fieldName) =>
        long.TryParse(wireValue, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new FormatException($"Cannot parse wire {fieldName} '{wireValue}' as a non-negative integer.");
}
