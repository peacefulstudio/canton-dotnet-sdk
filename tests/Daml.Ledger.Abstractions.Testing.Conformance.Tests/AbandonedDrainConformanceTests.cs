// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Daml.Runtime;
using Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Streams;
using Xunit;

namespace Daml.Ledger.Abstractions.Testing.Conformance.Tests;

public sealed class AbandonedDrainConformanceTests
{
    [Fact]
    public async Task Pre_cancelled_token_test_cancels_the_drain_it_abandons_when_the_budget_expires()
    {
        var client = new NeverEndingStreamClient();
        var kit = new NeverEndingStreamKit(client);

        var run = await Record.ExceptionAsync(
            () => kit.Cancelling_a_live_subscription_throws_OperationCanceledException());

        run.Should().NotBeNull();
        run!.Message.Should().Contain(nameof(TimeoutException));
        client.EnumeratorTokens.Should().ContainSingle()
            .Which.IsCancellationRequested.Should().BeTrue(
                "a drain the kit gave up on must not keep running into the next fact");
    }

    private sealed class NeverEndingStreamKit(NeverEndingStreamClient client)
        : LedgerClientConformanceTests<ConformanceProbe>
    {
        protected override ILedgerClient CreateClient() => client;

        protected override SubmitterInfo Reader { get; } = new Party("alice");

        protected override TimeSpan StreamTimeout => TimeSpan.FromMilliseconds(150);
    }

    private sealed class NeverEndingStreamClient : NotSupportedLedgerClient
    {
        private readonly List<CancellationToken> _enumeratorTokens = [];

        public IReadOnlyList<CancellationToken> EnumeratorTokens
        {
            get
            {
                lock (_enumeratorTokens)
                {
                    return [.. _enumeratorTokens];
                }
            }
        }

        public override IAsyncEnumerable<ContractStreamEvent<T>> SubscribeAsync<T>(
            SubmitterInfo submitter,
            LedgerOffset? fromOffset = null,
            LedgerOffset? toOffset = null,
            CancellationToken cancellationToken = default) =>
            new NeverEndingStream<T>(token =>
            {
                lock (_enumeratorTokens)
                {
                    _enumeratorTokens.Add(token);
                }
            });
    }

    private sealed class NeverEndingStream<T>(Action<CancellationToken> onEnumerate)
        : IAsyncEnumerable<ContractStreamEvent<T>>
        where T : ITemplate, IDamlRecord<T>
    {
        public IAsyncEnumerator<ContractStreamEvent<T>> GetAsyncEnumerator(CancellationToken cancellationToken = default)
        {
            onEnumerate(cancellationToken);
            return new NeverEndingEnumerator();
        }

        private sealed class NeverEndingEnumerator : IAsyncEnumerator<ContractStreamEvent<T>>
        {
            public ContractStreamEvent<T> Current => throw new InvalidOperationException();

            public ValueTask<bool> MoveNextAsync() =>
                new(new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously).Task);

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
