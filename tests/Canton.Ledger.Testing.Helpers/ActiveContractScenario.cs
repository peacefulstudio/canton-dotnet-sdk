// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Canton.Ledger.Testing.Helpers;

/// <summary>
/// Which <c>contract_entry</c> shape the participant delivered on the active-contract snapshot.
/// Each shape carries its synchronizer in a different field, which is exactly what
/// <see cref="ContractStreamProjectorParityTests"/> pins.
/// </summary>
public enum ActiveContractEntry
{
    /// <summary>An <c>ActiveContract</c>, whose synchronizer is its own <c>synchronizer_id</c>.</summary>
    Active,

    /// <summary>An <c>IncompleteUnassigned</c>, scoped to its unassigned event's <c>source</c>.</summary>
    IncompleteUnassigned,

    /// <summary>An <c>IncompleteAssigned</c>, scoped to its assigned event's <c>target</c>.</summary>
    IncompleteAssigned,
}

/// <summary>
/// Which interface view the participant attached to an entry's created event, alongside the
/// implementing template's own create argument. Only the interface-marker lane of
/// <see cref="ContractStreamProjectorParityTests"/> turns this lever.
/// </summary>
public enum InterfaceViewRendering
{
    /// <summary>No interface view at all, leaving an interface marker nothing to match.</summary>
    None,

    /// <summary>A view the participant computed, carrying <see cref="ActiveContractScenario.InterfaceViewValue"/>.</summary>
    Computed,

    /// <summary>A view whose <c>view_status</c> reports the participant could not compute it.</summary>
    ComputationFailed,

    /// <summary>A view whose <c>view_status</c> reports success yet which carries no view value.</summary>
    ValueOmitted,
}

/// <summary>
/// Which component of which identifier the scenario's own event carries as nothing but whitespace.
/// Every identifier an event carries is held to the same rule, so each transport's parity subclass
/// renders the one this names blank and leaves every other identifier well formed.
/// </summary>
public enum BlankIdentifierComponent
{
    /// <summary>Every identifier the event carries is well formed.</summary>
    None,

    /// <summary>The package id of the event's template identifier.</summary>
    TemplatePackageId,

    /// <summary>The module name of the event's template identifier.</summary>
    TemplateModuleName,

    /// <summary>The entity name of the event's template identifier.</summary>
    TemplateEntityName,

    /// <summary>The package id of the interface a created event's interface view names.</summary>
    InterfaceViewPackageId,

    /// <summary>The package id of an interface an archived or exercised event lists as implemented.</summary>
    ImplementedInterfacePackageId,

    /// <summary>The package id of the interface an exercised event's choice was exercised through.</summary>
    ExercisedInterfacePackageId,

    /// <summary>
    /// The package id of the template identifier on the unassigned event of an
    /// <see cref="ActiveContractEntry.IncompleteUnassigned"/> entry.
    /// </summary>
    UnassignedTemplatePackageId,
}

/// <summary>Renders the component a <see cref="BlankIdentifierComponent"/> names.</summary>
public static class BlankIdentifierComponentRendering
{
    /// <summary>The whitespace a blank identifier component is rendered as.</summary>
    public const string Blank = " ";

    /// <summary>
    /// <see cref="Blank"/> when <paramref name="blank"/> names <paramref name="component"/>, otherwise
    /// <paramref name="wellFormed"/>.
    /// </summary>
    public static string Render(this BlankIdentifierComponent blank, BlankIdentifierComponent component, string wellFormed) =>
        blank == component ? Blank : wellFormed;
}

/// <summary>
/// A transport-neutral description of one active-contract entry. Each transport's parity subclass
/// renders it into its own wire shape — protobuf messages for gRPC, a JSON body for HTTP — so the
/// shared assertions compare classification outcomes rather than encodings.
/// </summary>
public sealed record ActiveContractScenario
{
    /// <summary>The wire fixture values both transports render, so their outcomes are comparable.</summary>
    public const string ContractId = "00holding";

    /// <summary>The package id a well-formed created event's template identifier carries.</summary>
    public const string DefaultTemplatePackageId = "tmpl-pkg";

    /// <summary>The module name of <see cref="TemplateMarker"/>.</summary>
    public static string ModuleName { get; } = TemplateMarker.TemplateId.ModuleName;

    /// <summary>The package name of <see cref="TemplateMarker"/>, which every template event carries.</summary>
    public static string PackageName { get; } = TemplateMarker.PackageName;

    /// <summary>The entity name that classifies as <see cref="TemplateMarker"/>.</summary>
    public static string MatchingEntityName { get; } = TemplateMarker.TemplateId.EntityName;

    /// <summary>An entity name in the same module that does not classify as <see cref="TemplateMarker"/>.</summary>
    public const string OtherEntityName = "Other";

    /// <summary>The module name of <see cref="InterfaceMarker"/>.</summary>
    public static string InterfaceModuleName { get; } = InterfaceMarker.InterfaceId.ModuleName;

    /// <summary>The entity name of <see cref="InterfaceMarker"/>.</summary>
    public static string InterfaceEntityName { get; } = InterfaceMarker.InterfaceId.EntityName;

    /// <summary>The package id of <see cref="InterfaceMarker"/>.</summary>
    public static string InterfacePackageId { get; } = InterfaceMarker.PackageId;

    /// <summary>The field both the create argument and the interface view carry, with different values.</summary>
    public const string PayloadFieldName = "amount";

    /// <summary>The party field <see cref="TemplateMarker"/> decodes itself from.</summary>
    public const string OwnerFieldName = "owner";

    /// <summary>The party the create argument's owner field carries.</summary>
    public const string OwnerParty = "alice::ns1";

    /// <summary>The value the implementing template's create argument carries.</summary>
    public const string CreateArgumentValue = "create-argument-value";

    /// <summary>The value the participant-computed interface view carries.</summary>
    public const string InterfaceViewValue = "interface-view-value";

    /// <summary>The first party the transaction and reassignment events name as a witness.</summary>
    public const string FirstWitnessParty = "witness-one::ns1";

    /// <summary>The second party the transaction and reassignment events name as a witness.</summary>
    public const string SecondWitnessParty = "witness-two::ns1";

    /// <summary>The party the created events' contract key carries, distinct from <see cref="OwnerParty"/>.</summary>
    public const string ContractKeyParty = "key-holder::ns1";

    /// <summary>The base64 text of the hash the created events' contract key travels with.</summary>
    public const string ContractKeyHashBase64 = "AQID";

    /// <summary>The <c>view_status</c> code a successfully computed interface view reports.</summary>
    public const int ComputedViewStatusCode = 0;

    /// <summary>The <c>view_status</c> code a failed interface-view computation reports.</summary>
    public const int FailedViewStatusCode = 2;

    /// <summary>The offset the created event carries.</summary>
    public const long CreatedOffset = 42L;

    /// <summary>The synchronizer the entry carries, wherever its shape happens to put it.</summary>
    public const string SynchronizerId = "sync-1";

    /// <summary>The synchronizer on the far side of an entry's in-flight reassignment.</summary>
    public const string CounterpartSynchronizerId = "sync-counterpart";

    /// <summary>The offset the unassigned event of an <see cref="ActiveContractEntry.IncompleteUnassigned"/> carries.</summary>
    public const long UnassignedOffset = 43L;

    /// <summary>The reassignment id the unassigned event carries.</summary>
    public const string ReassignmentId = "reassignment-1";

    /// <summary>The reassignment counter the unassigned event carries.</summary>
    public const long ReassignmentCounter = 7L;

    /// <summary>Which contract-entry shape to render.</summary>
    public required ActiveContractEntry Entry { get; init; }

    /// <summary>The created event's entity name — the lever that decides whether the marker matches.</summary>
    public string EntityName { get; init; } = MatchingEntityName;

    /// <summary>Renders the created event with a contract key and its hash.</summary>
    public bool IncludeContractKey { get; init; }

    /// <summary>The package id the created event's template identifier carries.</summary>
    public string TemplatePackageId { get; init; } = DefaultTemplatePackageId;

    /// <summary>The identifier component the entry renders blank.</summary>
    public BlankIdentifierComponent BlankComponent { get; init; }

    /// <summary>The synchronizer the entry carries, or <c>null</c> to omit it entirely.</summary>
    public string? Synchronizer { get; init; } = SynchronizerId;

    /// <summary>Renders the entry with no created event at all.</summary>
    public bool OmitCreatedEvent { get; init; }

    /// <summary>The interface view the created event carries — the lever the interface-marker lane turns.</summary>
    public InterfaceViewRendering InterfaceView { get; init; } = InterfaceViewRendering.None;

    /// <summary>Renders the created event with no event offset, the way a participant that leaves it unset does.</summary>
    public bool OmitCreatedEventOffset { get; init; }

    /// <summary>The reassignment counter the unassigned event of an <see cref="ActiveContractEntry.IncompleteUnassigned"/> entry carries on the wire.</summary>
    public ulong UnassignedReassignmentCounterOnWire { get; init; } = (ulong)ReassignmentCounter;

    /// <summary>Renders the unassigned event of an <see cref="ActiveContractEntry.IncompleteUnassigned"/> entry with no event offset.</summary>
    public bool OmitUnassignedEventOffset { get; init; }

    /// <summary>Renders the created event with a malformed (negative) event offset, which no participant sends.</summary>
    public bool MalformedCreatedEventOffset { get; init; }

    /// <summary>Renders the unassigned event of an <see cref="ActiveContractEntry.IncompleteUnassigned"/> entry with a malformed (negative) event offset.</summary>
    public bool MalformedUnassignedEventOffset { get; init; }

    /// <summary>The offset of the snapshot the entry is projected under, or <c>null</c> to project it under no snapshot offset.</summary>
    public long? SnapshotOffset { get; init; }

    /// <summary>
    /// Renders an <see cref="ActiveContractEntry.IncompleteUnassigned"/> entry whose unassigned event
    /// carries no contract id, which the contract-id decoder rejects.
    /// </summary>
    public bool OmitUnassignedContractId { get; init; }
}
