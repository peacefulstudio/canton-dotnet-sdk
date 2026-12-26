// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Daml.Runtime.Commands;
using Daml.Runtime.Data;
using Daml.Runtime.Stdlib;
using Xunit;

namespace Daml.Runtime.Tests;

public class UnorderedHashTests
{
    private sealed record Colliding(string Name)
    {
        public override int GetHashCode() => 5;

        public bool Equals(Colliding? other) => other is not null && other.Name == Name;
    }

    [Fact]
    public void Add_does_not_cancel_two_equal_element_hashes()
    {
        var accumulator = UnorderedHash.Add(UnorderedHash.Add(0, 5), 5);

        accumulator.Should().NotBe(0);
    }

    [Fact]
    public void Add_gives_the_same_accumulator_whatever_the_order()
    {
        var forward = UnorderedHash.Add(UnorderedHash.Add(UnorderedHash.Add(0, 3), 5), 8);
        var backward = UnorderedHash.Add(UnorderedHash.Add(UnorderedHash.Add(0, 8), 5), 3);

        backward.Should().Be(forward);
    }

    [Fact]
    public void Set_hash_of_two_elements_with_equal_hashes_differs_from_the_empty_set_hash()
    {
        var pair = new Set<Colliding>([new Colliding("a"), new Colliding("b")]);

        pair.GetHashCode().Should().NotBe(new Set<Colliding>([]).GetHashCode());
    }

    [Fact]
    public void Set_hash_ignores_the_order_the_elements_were_added_in()
    {
        var forward = new Set<Colliding>([new Colliding("a"), new Colliding("b")]);
        var backward = new Set<Colliding>([new Colliding("b"), new Colliding("a")]);

        backward.GetHashCode().Should().Be(forward.GetHashCode());
    }

    [Fact]
    public void Dictionary_hash_of_two_entries_with_equal_hashes_is_not_zero()
    {
        var entries = new Dictionary<Colliding, long> { [new Colliding("a")] = 1, [new Colliding("b")] = 1 };

        DamlFieldCollections.Hash(entries).Should().NotBe(0);
    }

    [Fact]
    public void SubmitterInfo_hash_ignores_the_order_the_parties_were_added_in()
    {
        var alice = new Party("Alice::122012ab");
        var bob = new Party("Bob::122034cd");
        var carol = new Party("Carol::1220ef56");

        var forward = new SubmitterInfo(new HashSet<Party> { alice, bob }, new HashSet<Party> { carol });
        var backward = new SubmitterInfo(new HashSet<Party> { bob, alice }, new HashSet<Party> { carol });

        backward.GetHashCode().Should().Be(forward.GetHashCode());
    }
}
