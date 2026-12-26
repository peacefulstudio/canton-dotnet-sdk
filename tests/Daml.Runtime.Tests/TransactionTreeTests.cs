// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using AwesomeAssertions;
using Xunit;
using RuntimeIdentifier = Daml.Runtime.Data.Identifier;

namespace Daml.Runtime.Tests;

public class TransactionTreeTests
{
    private static readonly RuntimeIdentifier FooTemplateId = new("test-pkg", "Acme.Foo", "FooBar");

    [Fact]
    public void TransactionTree_root_events_preserve_transaction_order()
    {
        var first = MakeCreated("00first");
        var second = MakeCreated("00second");

        var tree = new TransactionTree("u1", LedgerOffset.At(1),[first, second]);

        tree.RootEvents.Should().HaveCount(2);
        tree.RootEvents[0].Should().BeSameAs(first);
        tree.RootEvents[1].Should().BeSameAs(second);
    }

    [Fact]
    public void TransactionTree_child_events_are_reachable_from_exercised_node()
    {
        var child = MakeCreated("00child");
        var exercise = MakeExercised("00parent", children: [child]);

        exercise.ChildEvents.Should().ContainSingle().Which.Should().BeSameAs(child);
    }

    [Fact]
    public void TreeEventCreated_defaults_InterfaceIds_to_empty()
    {
        MakeCreated("00solo").InterfaceIds.Should().BeEmpty();
    }

    [Fact]
    public void DescendantEvents_is_empty_for_created_event()
    {
        var created = MakeCreated("00solo");

        created.DescendantEvents().Should().BeEmpty();
    }

    [Fact]
    public void DescendantEvents_is_empty_for_exercised_event_without_children()
    {
        var exercise = MakeExercised("00leaf", children: []);

        exercise.DescendantEvents().Should().BeEmpty();
    }

    [Fact]
    public void DescendantEvents_enumerates_nested_children_depth_first()
    {
        var grandchild = MakeCreated("00grandchild");
        var innerExercise = MakeExercised("00inner", children: [grandchild]);
        var outerCreated = MakeCreated("00sibling");
        var outerExercise = MakeExercised("00outer", children: [innerExercise, outerCreated]);

        var descendants = outerExercise.DescendantEvents().ToList();

        descendants.Should().HaveCount(3);
        descendants[0].Should().BeSameAs(innerExercise);
        descendants[1].Should().BeSameAs(grandchild);
        descendants[2].Should().BeSameAs(outerCreated);
    }

    [Fact]
    public void DescendantEvents_handles_deeply_nested_trees_without_stack_overflow()
    {
        const int depth = 5000;
        var leaf = MakeCreated("leaf");
        var deepTree = ChainAbove(leaf, depth);

        var descendants = deepTree.DescendantEvents().ToList();

        descendants.Should().HaveCount(depth);
        descendants.Should().OnlyHaveUniqueItems();
        descendants[^1].Should().BeSameAs(leaf);
    }

    [Fact]
    public void TreeEventExercised_hashes_a_deep_tree_without_recursing_into_its_subtree()
    {
        var first = ChainAbove(MakeCreated("leaf"), depth: 5000);
        var second = ChainAbove(MakeCreated("leaf"), depth: 5000);

        first.GetHashCode().Should().Be(second.GetHashCode());
    }

    [Fact]
    public void TreeEventExercised_compares_child_events_by_content()
    {
        var first = MakeExercised("00outer", children: [MakeExercised("00inner", children: [MakeCreated("00leaf")])]);
        var second = MakeExercised("00outer", children: [MakeExercised("00inner", children: [MakeCreated("00leaf")])]);
        var otherLeaf = MakeExercised("00outer", children: [MakeExercised("00inner", children: [MakeCreated("00other")])]);

        first.Should().Be(second);
        first.GetHashCode().Should().Be(second.GetHashCode());
        first.Should().NotBe(otherLeaf);
    }

    [Fact]
    public void TreeEventExercised_compares_a_deep_tree_by_content_without_overflowing_the_stack()
    {
        const int depth = 50_000;
        var first = ChainAbove(MakeCreated("00leaf"), depth);
        var equalCopy = ChainAbove(MakeCreated("00leaf"), depth);
        var differingLeaf = ChainAbove(MakeCreated("00other"), depth);
        var verdicts = new List<bool>();
        Exception? failure = null;
        var compare = new Thread(
            () =>
            {
                try
                {
                    verdicts.Add(first.Equals(equalCopy));
                    verdicts.Add(first.Equals(differingLeaf));
                    verdicts.Add(first.Equals((object)equalCopy));
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            },
            maxStackSize: 1024 * 1024);

        compare.Start();
        compare.Join();

        failure.Should().BeNull();
        verdicts.Should().Equal(true, false, true);
    }

    [Fact]
    public void TreeEventExercised_is_unequal_when_a_nested_node_differs_in_one_field()
    {
        var baseline = MakeExercised("00outer", children: [MakeExercised("00inner", children: [MakeCreated("00leaf")])]);
        var otherChoice = MakeExercised("00outer", children: [MakeExercised("00inner", children: [MakeCreated("00leaf")], choiceName: "Other")]);
        var otherConsuming = MakeExercised("00outer", children: [MakeExercised("00inner", children: [MakeCreated("00leaf")], consuming: true)]);

        baseline.Equals(otherChoice).Should().BeFalse();
        baseline.Equals(otherConsuming).Should().BeFalse();
    }

    [Fact]
    public void TreeEventExercised_is_unequal_when_children_differ_in_count_or_kind()
    {
        var oneChild = MakeExercised("00outer", children: [MakeCreated("00leaf")]);
        var twoChildren = MakeExercised("00outer", children: [MakeCreated("00leaf"), MakeCreated("00leaf")]);
        var exercisedChild = MakeExercised("00outer", children: [MakeExercised("00leaf", children: [])]);

        oneChild.Equals(twoChildren).Should().BeFalse();
        oneChild.Equals(exercisedChild).Should().BeFalse();
        exercisedChild.Equals(oneChild).Should().BeFalse();
    }

    [Fact]
    public void TreeEventExercised_is_unequal_to_null_and_equal_to_itself()
    {
        var node = MakeExercised("00outer", children: [MakeCreated("00leaf")]);

        TreeEvent.Exercised? absent = null;
        var comparedWithNull = node.Equals(absent);
        var comparedWithItself = node.Equals(node);

        comparedWithNull.Should().BeFalse();
        comparedWithItself.Should().BeTrue();
    }

    [Fact]
    public void TransactionTree_compares_root_events_by_content()
    {
        var first = new TransactionTree("u1", LedgerOffset.At(1), [MakeCreated("00alice")]);
        var second = new TransactionTree("u1", LedgerOffset.At(1), [MakeCreated("00alice")]);
        var other = new TransactionTree("u1", LedgerOffset.At(1), [MakeCreated("00bob")]);

        first.Should().Be(second);
        first.GetHashCode().Should().Be(second.GetHashCode());
        first.Should().NotBe(other);
    }

    [Fact]
    public void TreeEventExercised_hash_distinguishes_nodes_differing_in_choice_name()
    {
        var node = MakeExercised("00node", children: []);

        node.GetHashCode().Should().NotBe((node with { ChoiceName = new ChoiceName("Other") }).GetHashCode());
    }

    [Fact]
    public void TreeEventExercised_hash_distinguishes_nodes_differing_in_acting_parties()
    {
        var node = MakeExercised("00node", children: []);

        node.GetHashCode().Should().NotBe(
            (node with { ActingParties = [new Party("mallory")] }).GetHashCode());
    }

    [Fact]
    public void TreeEventExercised_hash_distinguishes_nodes_differing_in_witness_parties()
    {
        var node = MakeExercised("00node", children: []);

        node.GetHashCode().Should().NotBe(
            (node with { WitnessParties = [new Party("mallory")] }).GetHashCode());
    }

    [Fact]
    public void TreeEventExercised_hash_distinguishes_nodes_differing_in_child_count()
    {
        var node = MakeExercised("00node", children: []);

        node.GetHashCode().Should().NotBe(
            (node with { ChildEvents = [MakeCreated("00child")] }).GetHashCode());
    }

    [Fact]
    public void TreeEventExercised_ToString_renders_the_child_events_as_a_count()
    {
        var node = MakeExercised("00parent", children: [MakeCreated("00child"), MakeCreated("00sibling")]);

        node.ToString().Should().Be(
            "Exercised { EventId = evt-00parent, ContractId = 00parent, "
            + $"TemplateId = {FooTemplateId}, InterfaceId = , ChoiceName = DoThing, "
            + $"ChoiceArgument = {DamlUnit.Instance}, ExerciseResult = {DamlUnit.Instance}, "
            + "Consuming = False, ActingParties = [alice], WitnessParties = [alice], "
            + "PackageName = , AcsDelta = True, ChildEvents.Count = 2 }");
    }

    [Fact]
    public void TreeEventExercised_ToString_bounds_a_deep_tree_to_the_node()
    {
        MakeExercised("00guard", children: [MakeCreated("00child")]).ToString().Should().Contain(
            "ChildEvents.Count = 1",
            "rendering the children instead overflows the stack on the deep tree below, and a "
            + "stack overflow kills the whole test process rather than failing this test");

        var deepTree = ChainAbove(MakeCreated("00leaf"), depth: 5000);
        string? rendered = null;
        Exception? failure = null;
        var render = new Thread(
            () =>
            {
                try
                {
                    rendered = deepTree.ToString();
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            },
            maxStackSize: 1024 * 1024);

        render.Start();
        render.Join();

        failure.Should().BeNull();
        rendered.Should().Contain("ChildEvents.Count = 1").And.NotContain("00leaf");
        rendered!.Length.Should().BeLessThan(500, "the render costs the node, not its subtree");
    }

    private static TreeEvent ChainAbove(TreeEvent leaf, int depth)
    {
        var tree = leaf;
        for (var level = 0; level < depth; level++)
        {
            tree = MakeExercised($"level-{level:D5}", children: [tree]);
        }

        return tree;
    }

    [Fact]
    public void DescendantEvents_enumerates_many_siblings_in_declared_order()
    {
        var children = Enumerable.Range(0, 50)
            .Select(i => (TreeEvent)MakeCreated($"00child-{i:D2}"))
            .ToList();
        var exercise = MakeExercised("00parent", children: [.. children]);

        var descendants = exercise.DescendantEvents().ToList();

        descendants.Should().Equal(children);
    }

    [Fact]
    public void DescendantEvents_preserves_pre_order_across_branching_and_depth()
    {
        const int chainLength = 200;
        TreeEvent tree = MakeCreated("leaf");

        for (int i = 0; i < chainLength; i++)
        {
            var sibling = MakeCreated($"sibling-{i:D3}");
            tree = MakeExercised($"level-{i:D3}", children: [tree, sibling]);
        }

        var descendants = tree.DescendantEvents().ToList();

        descendants.Should().Equal(ExpectedPreOrder(((TreeEvent.Exercised)tree).ChildEvents));
    }

    private static List<TreeEvent> ExpectedPreOrder(IReadOnlyList<TreeEvent> events)
    {
        var result = new List<TreeEvent>();

        foreach (var treeEvent in events)
        {
            result.Add(treeEvent);

            if (treeEvent is TreeEvent.Exercised exercised)
            {
                result.AddRange(ExpectedPreOrder(exercised.ChildEvents));
            }
        }

        return result;
    }

    [Fact]
    public void AllEvents_enumerates_roots_and_descendants_in_pre_order()
    {
        var child = MakeCreated("00child");
        var rootExercise = MakeExercised("00root-exercise", children: [child]);
        var rootCreated = MakeCreated("00root-created");
        var tree = new TransactionTree("u1", LedgerOffset.At(1),[rootExercise, rootCreated]);

        var all = tree.AllEvents().ToList();

        all.Should().HaveCount(3);
        all[0].Should().BeSameAs(rootExercise);
        all[1].Should().BeSameAs(child);
        all[2].Should().BeSameAs(rootCreated);
    }

    [Fact]
    public void AllEvents_throws_when_tree_is_null()
    {
        TransactionTree tree = null!;

        Action act = () => tree.AllEvents();

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void ToTransactionResult_flattens_created_events_with_the_create_arguments_as_payload()
    {
        var created = MakeCreated("00alice");
        var tree = new TransactionTree("u1", LedgerOffset.At(5), [created]);

        var result = tree.ToTransactionResult();

        result.UpdateId.Should().Be("u1");
        result.CompletionOffset.Should().Be(LedgerOffset.At(5));
        result.CreatedContracts.Should().ContainSingle();
        result.CreatedContracts[0].ContractId.Should().Be("00alice");
        result.CreatedContracts[0].TemplateId.Should().Be(FooTemplateId);
        result.CreatedContracts[0].Payload.Should().BeSameAs(created.CreateArguments);
    }

    [Fact]
    public void ToTransactionResult_leaves_command_id_absent_since_tree_carries_none()
    {
        var tree = new TransactionTree("u1", LedgerOffset.At(1),[MakeCreated("00alice")]);

        var result = tree.ToTransactionResult();

        result.CommandId.Should().BeNull();
    }

    [Fact]
    public void ToTransactionResult_preserves_the_paid_traffic_cost_of_the_tree()
    {
        var tree = new TransactionTree("u1", LedgerOffset.At(1), [MakeCreated("00alice")]) { PaidTrafficCost = 4096L };

        var result = tree.ToTransactionResult();

        result.PaidTrafficCost.Should().Be(4096L);
    }

    [Fact]
    public void ToTransactionResult_preserves_a_reported_zero_paid_traffic_cost()
    {
        var tree = new TransactionTree("u1", LedgerOffset.At(1), [MakeCreated("00alice")]) { PaidTrafficCost = 0L };

        var result = tree.ToTransactionResult();

        result.PaidTrafficCost.Should().Be(0L);
    }

    [Fact]
    public void ToTransactionResult_leaves_the_paid_traffic_cost_absent_when_the_tree_reports_none()
    {
        var tree = new TransactionTree("u1", LedgerOffset.At(1), [MakeCreated("00alice")]);

        var result = tree.ToTransactionResult();

        result.PaidTrafficCost.Should().BeNull();
    }

    [Fact]
    public void ToTransactionResult_preserves_interface_ids_on_created_contracts()
    {
        var interfaceId = new RuntimeIdentifier("test-pkg", "Acme.Foo", "IAsset");
        var created = MakeCreated("00iface") with { InterfaceIds = [interfaceId] };
        var tree = new TransactionTree("u1", LedgerOffset.At(1),[created]);

        var result = tree.ToTransactionResult();

        result.CreatedContracts.Should().ContainSingle()
            .Which.InterfaceIds.Should().ContainSingle().Which.Should().Be(interfaceId);
    }

    [Fact]
    public void ToTransactionResult_forwards_the_package_name_of_created_and_exercised_events()
    {
        var created = MakeCreated("00created") with { PackageName = "splice-amulet" };
        var exercised = MakeExercised("00exercised", children: []) with { PackageName = "splice-wallet" };
        var tree = new TransactionTree("u1", LedgerOffset.At(5), [created, exercised]);

        var result = tree.ToTransactionResult();

        result.CreatedContracts.Should().ContainSingle().Which.PackageName.Should().Be("splice-amulet");
        result.ExercisedEvents.Should().ContainSingle().Which.PackageName.Should().Be("splice-wallet");
    }

    [Fact]
    public void ToTransactionResult_forwards_the_undecoded_create_arguments_to_the_flattened_contract()
    {
        var undecoded = new DamlUndecodedJson("""{"owner":"alice::ns"}""");
        var created = MakeCreated("00alice") with { UndecodedCreateArguments = undecoded };
        var tree = new TransactionTree("u1", LedgerOffset.At(5), [created]);

        var result = tree.ToTransactionResult();

        result.CreatedContracts.Should().ContainSingle().Which.UndecodedPayload.Should().Be(
            new DamlUndecodedJson("""{"owner":"alice::ns"}"""));
    }

    [Fact]
    public void ToTransactionResult_forwards_every_created_field_to_the_flattened_contract()
    {
        var key = new ContractKey(DamlRecord.Create(DamlField.Create("owner", new DamlParty("alice"))), FooTemplateId);
        var createdAt = new DateTimeOffset(2026, 8, 24, 9, 30, 0, TimeSpan.Zero);
        var created = MakeCreated("00alice") with { ContractKey = key, CreatedAt = createdAt };
        var tree = new TransactionTree("u1", LedgerOffset.At(5), [created]);

        var result = tree.ToTransactionResult();

        var flattened = result.CreatedContracts.Should().ContainSingle().Which;
        flattened.EventId.Should().Be("evt-00alice");
        flattened.WitnessParties.Should().Equal(new Party("alice"), new Party("bob"), new Party("carol"));
        flattened.Signatories.Should().Equal(new Party("alice"));
        flattened.Observers.Should().Equal(new Party("bob"));
        flattened.ContractKey.Should().Be(key);
        flattened.CreatedAt.Should().Be(createdAt);
    }

    [Fact]
    public void ToTransactionResult_flattens_nested_exercised_events_in_pre_order()
    {
        var childCreate = MakeCreated("00child");
        var innerExercise = MakeExercised("00inner", children: [childCreate], choiceName: "Inner");
        var tree = new TransactionTree("u1", LedgerOffset.At(1),[innerExercise]);

        var result = tree.ToTransactionResult();

        result.ExercisedEvents.Should().ContainSingle().Which.ChoiceName.Should().Be(new ChoiceName("Inner"));
        result.CreatedContracts.Should().ContainSingle().Which.ContractId.Should().Be("00child");
    }

    [Fact]
    public void ToTransactionResult_numbers_exercised_nodes_in_pre_order_with_their_last_descendant()
    {
        var innerExercise = MakeExercised("00inner", children: [MakeCreated("00leaf")], choiceName: "Inner");
        var outerExercise = MakeExercised("00outer", children: [innerExercise, MakeCreated("00sibling")], choiceName: "Outer");
        var laterExercise = MakeExercised("00later", children: [], choiceName: "Later");
        var tree = new TransactionTree("u1", LedgerOffset.At(1), [outerExercise, MakeCreated("00root"), laterExercise]);

        var result = tree.ToTransactionResult();

        result.ExercisedEvents.Select(e => (e.ContractId, e.NodeId, e.LastDescendantNodeId)).Should().Equal(
            ("00outer", 0, 3),
            ("00inner", 1, 2),
            ("00later", 5, 5));
    }

    [Fact]
    public void ToTransactionResult_numbers_created_nodes_in_pre_order()
    {
        var innerExercise = MakeExercised("00inner", children: [MakeCreated("00leaf")], choiceName: "Inner");
        var outerExercise = MakeExercised("00outer", children: [innerExercise, MakeCreated("00sibling")], choiceName: "Outer");
        var tree = new TransactionTree("u1", LedgerOffset.At(1), [outerExercise, MakeCreated("00root")]);

        var result = tree.ToTransactionResult();

        result.CreatedContracts.Select(c => (c.ContractId, c.NodeId)).Should().Equal(
            ("00leaf", 2),
            ("00sibling", 3),
            ("00root", 4));
    }

    [Fact]
    public void ToTransactionResult_collects_archived_contract_ids_from_consuming_exercises()
    {
        var consuming = MakeExercised("00consumed", children: [], consuming: true);
        var nonConsuming = MakeExercised("00untouched", children: [], consuming: false);
        var tree = new TransactionTree("u1", LedgerOffset.At(1),[consuming, nonConsuming]);

        var result = tree.ToTransactionResult();

        result.ArchivedContractIds.Should().ContainSingle().Which.Should().Be("00consumed");
    }

    [Fact]
    public void ToTransactionResult_drops_a_contract_created_and_archived_in_the_same_transaction()
    {
        var inner = MakeExercised("00bb", children: [], choiceName: "Inner", consuming: true);
        var transientCreate = MakeCreated("00cc") with { AcsDelta = false };
        var transientArchive = MakeExercised("00cc", children: [], choiceName: "Archive", consuming: true)
            with { AcsDelta = false };
        var outer = MakeExercised("00aa", children: [inner, transientCreate, transientArchive], choiceName: "Outer");
        var tree = new TransactionTree("u1", LedgerOffset.At(1), [outer]);

        var result = tree.ToTransactionResult();

        result.CreatedContracts.Should().BeEmpty();
        result.ArchivedContractIds.Should().Equal("00bb");
    }

    [Fact]
    public void ToTransactionResult_keeps_every_exercise_numbered_in_pre_order_when_a_transient_contract_is_dropped()
    {
        var transientCreate = MakeCreated("00cc") with { AcsDelta = false };
        var transientArchive = MakeExercised("00cc", children: [], choiceName: "Archive", consuming: true)
            with { AcsDelta = false };
        var outer = MakeExercised("00aa", children: [transientCreate, transientArchive], choiceName: "Outer");
        var tree = new TransactionTree("u1", LedgerOffset.At(1), [outer]);

        var result = tree.ToTransactionResult();

        result.ExercisedEvents.Select(e => (e.ContractId, e.NodeId, e.LastDescendantNodeId)).Should().Equal(
            ("00aa", 0, 2),
            ("00cc", 2, 2));
    }

    [Fact]
    public void ToTransactionResult_keeps_only_the_created_events_the_ledger_marks_as_acs_delta()
    {
        var inDelta = MakeCreated("00kept") with { AcsDelta = true };
        var outsideDelta = MakeCreated("00dropped") with { AcsDelta = false };
        var tree = new TransactionTree("u1", LedgerOffset.At(1), [inDelta, outsideDelta]);

        var result = tree.ToTransactionResult();

        result.CreatedContracts.Should().ContainSingle().Which.ContractId.Should().Be("00kept");
    }

    [Fact]
    public void ToTransactionResult_archives_only_the_consuming_exercises_the_ledger_marks_as_acs_delta()
    {
        var inDelta = MakeExercised("00kept", children: [], consuming: true) with { AcsDelta = true };
        var outsideDelta = MakeExercised("00dropped", children: [], consuming: true) with { AcsDelta = false };
        var tree = new TransactionTree("u1", LedgerOffset.At(1), [inDelta, outsideDelta]);

        var result = tree.ToTransactionResult();

        result.ArchivedContractIds.Should().Equal("00kept");
        result.ExercisedEvents.Select(e => e.ContractId).Should().Equal("00kept", "00dropped");
    }

    [Fact]
    public void TreeEvent_is_in_the_acs_delta_unless_the_transport_says_otherwise()
    {
        MakeCreated("00solo").AcsDelta.Should().BeTrue();
        MakeExercised("00solo", children: []).AcsDelta.Should().BeTrue();
    }

    [Fact]
    public void ToTransactionResult_throws_when_tree_is_null()
    {
        TransactionTree tree = null!;

        Action act = () => tree.ToTransactionResult();

        act.Should().Throw<ArgumentNullException>();
    }

    private static TreeEvent.Created MakeCreated(string contractId) =>
        new(
            EventId: $"evt-{contractId}",
            ContractId: contractId,
            TemplateId: FooTemplateId,
            CreateArguments: DamlRecord.Create(DamlField.Create("owner", new DamlParty("alice"))),
            WitnessParties: [new Party("alice"), new Party("bob"), new Party("carol")],
            Signatories: [new Party("alice")],
            Observers: [new Party("bob")]);

    private static TreeEvent.Exercised MakeExercised(
        string contractId,
        EquatableArray<TreeEvent> children,
        string choiceName = "DoThing",
        bool consuming = false) =>
        new(
            EventId: $"evt-{contractId}",
            ContractId: contractId,
            TemplateId: FooTemplateId,
            InterfaceId: null,
            ChoiceName: new ChoiceName(choiceName),
            ChoiceArgument: DamlUnit.Instance,
            ExerciseResult: DamlUnit.Instance,
            Consuming: consuming,
            ActingParties: [new Party("alice")],
            WitnessParties: [new Party("alice")],
            ChildEvents: children);
}
