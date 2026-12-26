// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Text;
using System.Text.Json.Serialization;
using Daml.Runtime.Commands;
using Daml.Runtime.Data;
using Daml.Runtime.Serialization;

namespace Daml.Runtime.Contracts;

/// <summary>
/// Result of a submitted transaction, preserving the parent/child hierarchy
/// of its events. A tree-aware sibling of <see cref="TransactionResult"/>,
/// which flattens the same information into separate created/archived/exercised
/// lists. Use <see cref="TransactionTreeExtensions.ToTransactionResult"/> to
/// project a <see cref="TransactionTree"/> to that flattened shape.
/// </summary>
/// <param name="UpdateId">Ledger-assigned update identifier.</param>
/// <param name="CompletionOffset">Offset at which the transaction was committed.</param>
/// <param name="RootEvents">The transaction's top-level events, in transaction
/// order. Events caused by an exercise (its sub-creates and sub-exercises) are
/// not repeated here — they nest under that exercise's
/// <see cref="TreeEvent.Exercised.ChildEvents"/>.</param>
public sealed record TransactionTree(
    string UpdateId,
    LedgerOffset CompletionOffset,
    EquatableArray<TreeEvent> RootEvents)
{
    /// <summary>
    /// The traffic cost, in bytes, of the confirmation request the submitting participant paid
    /// for this transaction; <c>null</c> when the participant reported none. It is the
    /// confirmation-request cost only, so the estimate it is comparable to is
    /// <c>TrafficCostEstimate.ConfirmationRequestCost</c>, never <c>TrafficCostEstimate.TotalCost</c>,
    /// which also counts the confirmation responses and will always look larger. It is <c>null</c>
    /// when the transaction was initiated by another participant, initiated offline through the
    /// repair service, or processed before the participant served traffic cost, and when it was
    /// read for a party that did not submit it. A reported zero stays <c>0</c>.
    /// </summary>
    public long? PaidTrafficCost { get; init; }
}

/// <summary>
/// A single node in a <see cref="TransactionTree"/>: either a contract
/// creation (<see cref="Created"/>) or a choice exercise (<see cref="Exercised"/>).
/// Exercise nodes carry the events they directly caused, preserving the
/// ledger's causal hierarchy.
/// </summary>
/// <remarks>
/// Serializes through <see cref="System.Text.Json"/> as the arm's own object with a
/// <c>"$case"</c> discriminator naming the arm, e.g. <c>{"$case":"Created","EventId":"1:0",…}</c>,
/// and an <see cref="Exercised"/> arm's <see cref="Exercised.ChildEvents"/> are written the same
/// way, so a whole tree reads back as itself. <see cref="System.Text.Json.JsonSerializerOptions.MaxDepth"/>
/// bounds how deep a tree may nest, on write as on read. Each level of exercise adds two to the JSON depth,
/// the node's object and its <see cref="Exercised.ChildEvents"/> array, so the default of 64 carries a chain
/// of 32 nested exercises, or 30 when the innermost event is a created contract whose argument record has no
/// fields. Arguments and results nested inside the tree lower that figure, and a deeper tree is refused with a
/// <see cref="System.Text.Json.JsonException"/> until <c>MaxDepth</c> is raised.
/// </remarks>
[JsonConverter(typeof(TreeEventJsonConverter))]
public abstract record TreeEvent
{
    private TreeEvent()
    {
    }

    /// <summary>
    /// Enumerates every event nested under this one, in depth-first pre-order.
    /// Safe on arbitrarily deep trees — traversal does not use call-stack
    /// recursion, so it cannot overflow the stack. Empty for
    /// <see cref="Created"/> events and for <see cref="Exercised"/> events
    /// with no <see cref="Exercised.ChildEvents"/>.
    /// </summary>
    public IEnumerable<TreeEvent> DescendantEvents()
    {
        if (this is not Exercised exercised)
        {
            yield break;
        }

        var stack = new Stack<TreeEvent>();
        PushChildrenInPreOrder(stack, exercised.ChildEvents);

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            yield return current;

            if (current is Exercised currentExercised && currentExercised.ChildEvents.Count > 0)
            {
                PushChildrenInPreOrder(stack, currentExercised.ChildEvents);
            }
        }
    }

    private static void PushChildrenInPreOrder(Stack<TreeEvent> stack, EquatableArray<TreeEvent> children)
    {
        for (var i = children.Count - 1; i >= 0; i--)
        {
            stack.Push(children[i]);
        }
    }

    /// <summary>
    /// A contract creation node in a <see cref="TransactionTree"/>.
    /// </summary>
    /// <param name="EventId">The ledger-assigned event identifier.</param>
    /// <param name="ContractId">The on-ledger contract ID of the created contract. Must not be null,
    /// empty or whitespace; the record throws <see cref="ArgumentException"/> otherwise, at
    /// construction and through a <c>with</c> expression. A <c>System.Text.Json</c> read with a blank
    /// id throws the same <see cref="ArgumentException"/>, not a <see cref="System.Text.Json.JsonException"/>.</param>
    /// <param name="TemplateId">The template identifier (package + module + entity).</param>
    /// <param name="CreateArguments">Wire-level create-argument payload.</param>
    /// <param name="WitnessParties">Parties notified of this event.</param>
    /// <param name="Signatories">Parties that authorized the contract's creation.</param>
    /// <param name="Observers">Parties with read access to the contract.</param>
    /// <param name="ContractKey">The contract's key, when its template declares one;
    /// <c>null</c> otherwise. Mirrors <see cref="CreatedEvent.ContractKey"/>.</param>
    /// <param name="CreatedAt">Ledger-effective time at which the contract was created;
    /// <c>null</c> when the transport does not supply it. Mirrors
    /// <see cref="CreatedEvent.CreatedAt"/>.</param>
    public sealed record Created(
        [property: JsonPropertyOrder(-2)] string EventId,
        string ContractId,
        Identifier TemplateId,
        DamlRecord CreateArguments,
        EquatableArray<Party> WitnessParties,
        EquatableArray<Party> Signatories,
        EquatableArray<Party> Observers,
        ContractKey? ContractKey = null,
        DateTimeOffset? CreatedAt = null) : TreeEvent
    {
        private readonly string _contractId = ReadSideContractId.Require(ContractId, nameof(ContractId));

        /// <summary>The on-ledger contract ID of the created contract (non-null, non-whitespace).</summary>
        [JsonPropertyOrder(-1)]
        public string ContractId
        {
            get => _contractId;
            init => _contractId = ReadSideContractId.Require(value, nameof(ContractId));
        }

        /// <summary>
        /// Interface ids the participant computed for this created event
        /// (Canton gRPC <c>CreatedEvent.interface_views[].interface_id</c>).
        /// Defaults to empty — populated by ledger-client transport
        /// implementations for interface-only consumption, where a contract is
        /// known only as an interface and must be dispatched at runtime. Flattened
        /// through to <see cref="CreatedContract.InterfaceIds"/> by
        /// <see cref="TransactionTreeExtensions.ToTransactionResult"/>.
        /// </summary>
        public EquatableArray<Identifier> InterfaceIds { get; init; }

        /// <summary>
        /// The create arguments as the Daml-LF JSON the participant sent, when the transport could not decode
        /// them because the process holds no generated type for <see cref="TemplateId"/> (or holds more than
        /// one) — <see langword="null"/> when <see cref="CreateArguments"/> was decoded. In that case
        /// <see cref="CreateArguments"/> is an empty record. Flattened through to
        /// <see cref="CreatedContract.UndecodedPayload"/> by <see cref="TransactionTreeExtensions.ToTransactionResult"/>.
        /// </summary>
        public DamlUndecodedJson? UndecodedCreateArguments { get; init; }

        /// <summary>
        /// The name of the package that defines <see cref="TemplateId"/> (Canton <c>CreatedEvent.package_name</c>);
        /// <see langword="null"/> when the transport reported none. Flattened through to
        /// <see cref="CreatedContract.PackageName"/> by <see cref="TransactionTreeExtensions.ToTransactionResult"/>.
        /// </summary>
        public string? PackageName { get; init; }

        /// <summary>
        /// Whether the ledger reports this event as part of the ACS_DELTA-shaped stream of the same
        /// transaction (Canton <c>CreatedEvent.acs_delta</c>), the events that change which contracts are
        /// active. <see langword="false"/> for a contract created and archived within the one transaction.
        /// <see cref="TransactionTreeExtensions.ToTransactionResult"/> keeps a created contract only when this
        /// is <see langword="true"/>. Defaults to <see langword="true"/> for a tree built by hand; the ledger
        /// client transports always set it from the wire.
        /// </summary>
        public bool AcsDelta { get; init; } = true;
    }

    /// <summary>
    /// A choice-exercise node in a <see cref="TransactionTree"/>. Carries the
    /// wire-level <see cref="ChoiceArgument"/> and <see cref="ExerciseResult"/>,
    /// consistent with <see cref="ExercisedEvent"/>, plus the events this
    /// exercise directly caused as <see cref="ChildEvents"/>.
    /// </summary>
    /// <param name="EventId">The ledger-assigned event identifier.</param>
    /// <param name="ContractId">The on-ledger contract ID the choice was exercised on. Must not be null,
    /// empty or whitespace; the record throws <see cref="ArgumentException"/> otherwise, at
    /// construction and through a <c>with</c> expression. A <c>System.Text.Json</c> read with a blank
    /// id throws the same <see cref="ArgumentException"/>, not a <see cref="System.Text.Json.JsonException"/>.</param>
    /// <param name="TemplateId">The template that defines the exercised choice. The package
    /// id may differ from the target contract's package id when the contract has been
    /// upgraded or downgraded.</param>
    /// <param name="InterfaceId">When the choice is inherited from an interface, the
    /// interface identifier; <c>null</c> for choices defined directly on the template.</param>
    /// <param name="ChoiceName">The choice that was exercised on the target contract.</param>
    /// <param name="ChoiceArgument">The argument value passed to the choice. Wire-level
    /// <see cref="DamlValue"/>; codegen-emitted wrappers deserialize to the typed argument.</param>
    /// <param name="ExerciseResult">The result returned by the choice. Wire-level
    /// <see cref="DamlValue"/>; codegen-emitted wrappers deserialize to the typed return.</param>
    /// <param name="Consuming">Whether the exercise consumed (archived) the target contract.</param>
    /// <param name="ActingParties">Parties that exercised the choice.</param>
    /// <param name="WitnessParties">Parties notified of this event.</param>
    /// <param name="ChildEvents">The events this exercise directly caused — its
    /// sub-creates and sub-exercises — in transaction order.</param>
    public sealed record Exercised(
        [property: JsonPropertyOrder(-2)] string EventId,
        string ContractId,
        Identifier TemplateId,
        Identifier? InterfaceId,
        ChoiceName ChoiceName,
        DamlValue ChoiceArgument,
        DamlValue ExerciseResult,
        bool Consuming,
        EquatableArray<Party> ActingParties,
        EquatableArray<Party> WitnessParties,
        EquatableArray<TreeEvent> ChildEvents) : TreeEvent
    {
        private readonly string _contractId = ReadSideContractId.Require(ContractId, nameof(ContractId));

        /// <summary>The on-ledger contract ID the choice was exercised on (non-null, non-whitespace).</summary>
        [JsonPropertyOrder(-1)]
        public string ContractId
        {
            get => _contractId;
            init => _contractId = ReadSideContractId.Require(value, nameof(ContractId));
        }

        /// <summary>
        /// The name of the package that defines <see cref="TemplateId"/> (Canton <c>ExercisedEvent.package_name</c>);
        /// <see langword="null"/> when the transport reported none. Flattened through to
        /// <see cref="ExercisedEvent.PackageName"/> by <see cref="TransactionTreeExtensions.ToTransactionResult"/>.
        /// </summary>
        public string? PackageName { get; init; }

        /// <summary>
        /// Whether the ledger reports this event as part of the ACS_DELTA-shaped stream of the same
        /// transaction (Canton <c>ExercisedEvent.acs_delta</c>). A consuming exercise of a contract created
        /// within the same transaction is <see langword="false"/>.
        /// <see cref="TransactionTreeExtensions.ToTransactionResult"/> lists the target of a consuming
        /// exercise in <see cref="TransactionResult.ArchivedContractIds"/> only when this is
        /// <see langword="true"/>. Defaults to <see langword="true"/> for a tree built by hand; the ledger
        /// client transports always set it from the wire.
        /// </summary>
        public bool AcsDelta { get; init; } = true;

        /// <summary>
        /// Compares every declared member and, node by node, the <see cref="ChildEvents"/> by content,
        /// in the same order and with the same verdict as the record's synthesized equality. The walk
        /// keeps its own stack of node pairs instead of recursing, so comparing two deep trees costs
        /// heap rather than call stack and cannot overflow it.
        /// </summary>
        /// <param name="other">The node to compare with.</param>
        /// <returns><see langword="true"/> when every member and every descendant is equal.</returns>
        public bool Equals(Exercised? other)
        {
            if (ReferenceEquals(this, other))
            {
                return true;
            }

            if (other is null)
            {
                return false;
            }

            var pending = new Stack<(Exercised Left, Exercised Right)>();
            pending.Push((this, other));
            while (pending.Count > 0)
            {
                var (left, right) = pending.Pop();
                if (!left.HasSameMembersAs(right) || left.ChildEvents.Count != right.ChildEvents.Count)
                {
                    return false;
                }

                for (var index = 0; index < left.ChildEvents.Count; index++)
                {
                    switch (left.ChildEvents[index], right.ChildEvents[index])
                    {
                        case (Exercised leftChild, Exercised rightChild):
                            if (!ReferenceEquals(leftChild, rightChild))
                            {
                                pending.Push((leftChild, rightChild));
                            }

                            break;
                        case (Created leftChild, Created rightChild):
                            if (!leftChild.Equals(rightChild))
                            {
                                return false;
                            }

                            break;
                        default:
                            return false;
                    }
                }
            }

            return true;
        }

        private bool HasSameMembersAs(Exercised other) =>
            EqualityComparer<string>.Default.Equals(EventId, other.EventId)
            && EqualityComparer<string>.Default.Equals(ContractId, other.ContractId)
            && EqualityComparer<Identifier>.Default.Equals(TemplateId, other.TemplateId)
            && EqualityComparer<Identifier?>.Default.Equals(InterfaceId, other.InterfaceId)
            && EqualityComparer<ChoiceName>.Default.Equals(ChoiceName, other.ChoiceName)
            && EqualityComparer<DamlValue>.Default.Equals(ChoiceArgument, other.ChoiceArgument)
            && EqualityComparer<DamlValue>.Default.Equals(ExerciseResult, other.ExerciseResult)
            && Consuming == other.Consuming
            && EqualityComparer<EquatableArray<Party>>.Default.Equals(ActingParties, other.ActingParties)
            && EqualityComparer<EquatableArray<Party>>.Default.Equals(WitnessParties, other.WitnessParties)
            && EqualityComparer<string?>.Default.Equals(PackageName, other.PackageName)
            && AcsDelta == other.AcsDelta;

        /// <summary>
        /// Hashes the declared fields, folding in the number of <see cref="ChildEvents"/> rather
        /// than the children themselves. Equal nodes still hash alike, since equal trees have
        /// equal child counts, but hashing a node costs the node rather than its subtree, so a
        /// deep tree cannot overflow the stack here any more than it can in
        /// <see cref="DescendantEvents"/>.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The synthesized hash this replaces also folded in the record's
        /// <c>EqualityContract</c>; this one does not. Both <see cref="Created"/> and
        /// <see cref="Exercised"/> are sealed, so cross-type hash collisions are bounded to those
        /// two concrete types, and their disjoint field sets make an actual collision essentially
        /// impossible. Equality, not the hash, decides.
        /// </para>
        /// <para>
        /// Equality is bounded the same way: <see cref="Equals(Exercised)"/> walks the two trees
        /// with an explicit stack, so a set or dictionary lookup that finds an equal-hashing entry
        /// cannot overflow the call stack however deep the trees nest.
        /// </para>
        /// </remarks>
        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(EventId);
            hash.Add(ContractId);
            hash.Add(TemplateId);
            hash.Add(InterfaceId);
            hash.Add(ChoiceName);
            hash.Add(ChoiceArgument);
            hash.Add(ExerciseResult);
            hash.Add(Consuming);
            hash.Add(ActingParties);
            hash.Add(WitnessParties);
            hash.Add(PackageName);
            hash.Add(AcsDelta);
            hash.Add(ChildEvents.Count);
            return hash.ToHashCode();
        }

        /// <summary>
        /// Renders the declared fields, printing the number of <see cref="ChildEvents"/> rather
        /// than the children themselves, so rendering a node costs the node rather than its
        /// subtree and a deep tree cannot overflow the stack here any more than it can in
        /// <see cref="DescendantEvents"/>.
        /// </summary>
        protected override bool PrintMembers(StringBuilder builder)
        {
            builder.Append("EventId = ").Append(EventId)
                .Append(", ContractId = ").Append(ContractId)
                .Append(", TemplateId = ").Append(TemplateId)
                .Append(", InterfaceId = ").Append(InterfaceId)
                .Append(", ChoiceName = ").Append(ChoiceName)
                .Append(", ChoiceArgument = ").Append(ChoiceArgument)
                .Append(", ExerciseResult = ").Append(ExerciseResult)
                .Append(", Consuming = ").Append(Consuming)
                .Append(", ActingParties = ").Append(ActingParties)
                .Append(", WitnessParties = ").Append(WitnessParties)
                .Append(", PackageName = ").Append(PackageName)
                .Append(", AcsDelta = ").Append(AcsDelta)
                .Append(", ChildEvents.Count = ").Append(ChildEvents.Count);
            return true;
        }
    }
}
