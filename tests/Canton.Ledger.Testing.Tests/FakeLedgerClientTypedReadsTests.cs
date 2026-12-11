// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Daml.Runtime;
using Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Outcomes;
using Daml.Runtime.Data;
using Daml.Runtime.Streams;
using Xunit;

namespace Canton.Ledger.Testing.Tests;

public class FakeLedgerClientTypedReadsTests
{
    private static readonly Party Alice = new("alice");
    private static readonly SynchronizerId Sync = (SynchronizerId)"sync1";
    private static readonly DemoAsset Payload = new(Alice, Alice, "GOLD", 1m);

    private static AcsSnapshotEntry<DemoAsset> CreatedAt(long offset) =>
        LedgerEvents.Created(new ContractId<DemoAsset>($"cid{offset}"), Payload, null, LedgerOffset.At(offset), Sync, [Alice]);

    private static CreatedContract<DemoAsset> ContractWithId(string id) =>
        new(new ContractId<DemoAsset>(id), Payload, null, [Alice]);

    [Fact]
    public async Task GetContractAsync_returns_the_staged_contract()
    {
        var contract = ContractWithId("cid1");
        var client = FakeLedgerClient.Create().WithContract(contract).Build();

        var result = await client.GetContractAsync(new ContractId<DemoAsset>("cid1"), (SubmitterInfo)Alice, cancellationToken: TestContext.Current.CancellationToken);

        result.Should().Be(contract);
    }

    [Fact]
    public async Task GetContractAsync_for_an_unstaged_id_throws_descriptive_NotSupportedException()
    {
        var client = FakeLedgerClient.Create().WithContract(ContractWithId("cid1")).Build();

        var act = () => client.GetContractAsync(new ContractId<DemoAsset>("cid2"), (SubmitterInfo)Alice, cancellationToken: TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<NotSupportedException>())
            .Which.Message.Should().Contain("cid2").And.Contain("WithContract<DemoAsset>");
    }

    [Fact]
    public async Task GetEventsByContractIdAsync_returns_the_staged_lifecycle()
    {
        var lifecycle = new ContractLifecycle<DemoAsset>(
            new ContractStreamEvent<DemoAsset>.Created(new ContractId<DemoAsset>("cid1"), Payload, null, LedgerOffset.At(5), Sync, [Alice]),
            null);
        var client = FakeLedgerClient.Create().WithContractLifecycle(new ContractId<DemoAsset>("cid1"), lifecycle).Build();

        var result = await client.GetEventsByContractIdAsync(new ContractId<DemoAsset>("cid1"), (SubmitterInfo)Alice, cancellationToken: TestContext.Current.CancellationToken);

        result.Should().Be(lifecycle);
    }

    [Fact]
    public async Task GetEventsByContractIdAsync_unstaged_throws_descriptive_NotSupportedException()
    {
        var client = FakeLedgerClient.Create().Build();

        var act = () => client.GetEventsByContractIdAsync(new ContractId<DemoAsset>("cid1"), (SubmitterInfo)Alice, cancellationToken: TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<NotSupportedException>())
            .Which.Message.Should().Contain("WithContractLifecycle<DemoAsset>");
    }

    [Fact]
    public async Task GetEventsByContractIdAsync_returns_the_staged_interface_lifecycle()
    {
        var contractId = new ContractId<IDemoHoldingView>("cid1");
        var lifecycle = new InterfaceContractLifecycle<IDemoHoldingView, DemoHoldingView>(
            new InterfaceStreamEvent<IDemoHoldingView, DemoHoldingView>.Created(
                contractId, new DemoHoldingView(42.5m), null, LedgerOffset.At(5), Sync, [Alice]),
            new InterfaceStreamEvent<IDemoHoldingView, DemoHoldingView>.Archived(contractId, LedgerOffset.At(9), Sync, [Alice]));
        ICantonLedgerClient client = FakeLedgerClient.Create().WithInterfaceContractLifecycle(contractId, lifecycle).Build();

        var result = await client.GetEventsByContractIdAsync<IDemoHoldingView, DemoHoldingView>(
            contractId, (SubmitterInfo)Alice, cancellationToken: TestContext.Current.CancellationToken);

        result.Should().Be(lifecycle);
    }

    [Fact]
    public async Task GetEventsByContractIdAsync_interface_unstaged_throws_descriptive_NotSupportedException()
    {
        ICantonLedgerClient client = FakeLedgerClient.Create().Build();

        var act = () => client.GetEventsByContractIdAsync<IDemoHoldingView, DemoHoldingView>(
            new ContractId<IDemoHoldingView>("cid1"), (SubmitterInfo)Alice, cancellationToken: TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<NotSupportedException>())
            .Which.Message.Should().Contain("WithInterfaceContractLifecycle<IDemoHoldingView, DemoHoldingView>");
    }

    [Fact]
    public async Task GetEventsByContractIdAsync_keeps_template_and_interface_lifecycles_apart_for_the_same_id()
    {
        var templateLifecycle = new ContractLifecycle<DemoAsset>(
            new ContractStreamEvent<DemoAsset>.Created(new ContractId<DemoAsset>("cid1"), Payload, null, LedgerOffset.At(5), Sync, [Alice]),
            null);
        var interfaceLifecycle = new InterfaceContractLifecycle<IDemoHoldingView, DemoHoldingView>(null, null);
        ICantonLedgerClient client = FakeLedgerClient.Create()
            .WithContractLifecycle(new ContractId<DemoAsset>("cid1"), templateLifecycle)
            .WithInterfaceContractLifecycle(new ContractId<IDemoHoldingView>("cid1"), interfaceLifecycle)
            .Build();

        var template = await client.GetEventsByContractIdAsync(
            new ContractId<DemoAsset>("cid1"), (SubmitterInfo)Alice, cancellationToken: TestContext.Current.CancellationToken);
        var viewed = await client.GetEventsByContractIdAsync<IDemoHoldingView, DemoHoldingView>(
            new ContractId<IDemoHoldingView>("cid1"), (SubmitterInfo)Alice, cancellationToken: TestContext.Current.CancellationToken);

        template.Should().Be(templateLifecycle);
        viewed.Should().Be(interfaceLifecycle);
    }

    [Fact]
    public async Task GetDisclosureAsync_returns_the_staged_disclosure()
    {
        var disclosure = new DisclosedContract("cid1", new Identifier("pkg", "Module", "DemoAsset"), new byte[] { 1, 2, 3 }) { SynchronizerId = Sync };
        var client = FakeLedgerClient.Create().WithDisclosure(new ContractId<DemoAsset>("cid1"), disclosure).Build();

        var result = await client.GetDisclosureAsync(
            new ContractId<DemoAsset>("cid1"), (SubmitterInfo)Alice, cancellationToken: TestContext.Current.CancellationToken);

        result.Should().Be(disclosure);
    }

    [Fact]
    public async Task GetDisclosureAsync_serves_a_staged_disclosure_through_an_interface_type_parameter()
    {
        var disclosure = new DisclosedContract("cid1", new Identifier("pkg", "Module", "DemoAsset"), new byte[] { 1, 2, 3 }) { SynchronizerId = Sync };
        var client = FakeLedgerClient.Create().WithDisclosure(new ContractId<DemoAsset>("cid1"), disclosure).Build();

        var result = await client.GetDisclosureAsync(
            new ContractId<IDemoHolding>("cid1"), (SubmitterInfo)Alice, cancellationToken: TestContext.Current.CancellationToken);

        result.Should().Be(disclosure);
    }

    [Fact]
    public async Task GetDisclosureAsync_returns_null_for_a_contract_with_no_staged_disclosure()
    {
        var client = FakeLedgerClient.Create().Build();

        var result = await client.GetDisclosureAsync(
            new ContractId<DemoAsset>("cid1"), (SubmitterInfo)Alice, cancellationToken: TestContext.Current.CancellationToken);

        result.Should().BeNull();
    }

    [Fact]
    public async Task GetDisclosureAsync_ignores_the_timeout_like_the_other_staged_reads()
    {
        var disclosure = new DisclosedContract("cid1", new Identifier("pkg", "Module", "DemoAsset"), new byte[] { 1 });
        var client = FakeLedgerClient.Create().WithDisclosure(new ContractId<DemoAsset>("cid1"), disclosure).Build();

        var result = await client.GetDisclosureAsync(
            new ContractId<DemoAsset>("cid1"), (SubmitterInfo)Alice, TimeSpan.FromMilliseconds(1), TestContext.Current.CancellationToken);

        result.Should().Be(disclosure);
    }

    [Fact]
    public async Task GetActiveContractsPageAsync_serves_first_page_then_the_page_after_the_requested_token()
    {
        var first = new AcsPage<DemoAsset>([CreatedAt(1)], LedgerOffset.At(9), new LedgerPageToken("dG9rZW4x"));
        var second = new AcsPage<DemoAsset>([CreatedAt(2)], LedgerOffset.At(9), null);
        var client = FakeLedgerClient.Create().WithActiveContractsPages(first, second).Build();

        var page1 = await client.GetActiveContractsPageAsync<DemoAsset>((SubmitterInfo)Alice, cancellationToken: TestContext.Current.CancellationToken);
        var page2 = await client.GetActiveContractsPageAsync<DemoAsset>((SubmitterInfo)Alice, pageToken: new LedgerPageToken("dG9rZW4x"), cancellationToken: TestContext.Current.CancellationToken);

        page1.Should().Be(first);
        page2.Should().Be(second);
    }

    [Fact]
    public async Task GetActiveContractsPageAsync_at_ledger_begin_answers_the_empty_snapshot_without_a_staged_page()
    {
        var client = FakeLedgerClient.Create().WithActiveContractsPages(new AcsPage<DemoAsset>([CreatedAt(1)], LedgerOffset.At(9), null)).Build();

        var page = await client.GetActiveContractsPageAsync<DemoAsset>(
            (SubmitterInfo)Alice, LedgerOffset.Begin, cancellationToken: TestContext.Current.CancellationToken);

        page.Should().Be(new AcsPage<DemoAsset>([], LedgerOffset.Begin, null));
    }

    [Fact]
    public async Task GetActiveContractsPageAsync_with_an_unknown_token_throws_ArgumentException()
    {
        var first = new AcsPage<DemoAsset>([CreatedAt(1)], LedgerOffset.At(9), null);
        var client = FakeLedgerClient.Create().WithActiveContractsPages(first).Build();

        var act = () => client.GetActiveContractsPageAsync<DemoAsset>((SubmitterInfo)Alice, pageToken: new LedgerPageToken("bm9wZQ=="), cancellationToken: TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task GetActiveContractsPageAsync_unstaged_throws_descriptive_NotSupportedException()
    {
        var client = FakeLedgerClient.Create().Build();

        var act = () => client.GetActiveContractsPageAsync<DemoAsset>((SubmitterInfo)Alice, cancellationToken: TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<NotSupportedException>())
            .Which.Message.Should().Contain("WithActiveContractsPages<DemoAsset>");
    }

    [Fact]
    public async Task GetLatestPrunedOffsetsAsync_returns_the_staged_offsets()
    {
        var offsets = new PrunedOffsets(LedgerOffset.At(3), LedgerOffset.At(2));
        var client = FakeLedgerClient.Create().WithPrunedOffsets(offsets).Build();

        var result = await client.GetLatestPrunedOffsetsAsync(cancellationToken: TestContext.Current.CancellationToken);

        result.Should().Be(offsets);
    }

    [Fact]
    public async Task GetLatestPrunedOffsetsAsync_unstaged_throws_descriptive_NotSupportedException()
    {
        var client = FakeLedgerClient.Create().Build();

        var act = () => client.GetLatestPrunedOffsetsAsync(cancellationToken: TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<NotSupportedException>())
            .Which.Message.Should().Contain("WithPrunedOffsets");
    }

    [Fact]
    public async Task ConvertRecordTimeToOffsetAsync_returns_the_offset_staged_for_the_record_time_and_synchronizer()
    {
        var recordTime = new DateTimeOffset(2026, 11, 4, 13, 5, 7, TimeSpan.Zero);
        var client = FakeLedgerClient.Create()
            .WithRecordTimeOffset(recordTime, Sync, LedgerOffset.At(41))
            .WithRecordTimeOffset(recordTime.AddSeconds(1), Sync, LedgerOffset.At(42))
            .Build();

        var result = await client.ConvertRecordTimeToOffsetAsync(
            new DateTimeOffset(2026, 11, 4, 15, 5, 8, TimeSpan.FromHours(2)), Sync, cancellationToken: TestContext.Current.CancellationToken);

        result.Should().Be(LedgerOffset.At(42));
    }

    [Fact]
    public async Task ConvertRecordTimeToOffsetAsync_for_a_synchronizer_with_nothing_staged_throws_descriptive_NotSupportedException()
    {
        var recordTime = new DateTimeOffset(2026, 11, 4, 13, 5, 7, TimeSpan.Zero);
        var client = FakeLedgerClient.Create().WithRecordTimeOffset(recordTime, Sync, LedgerOffset.At(41)).Build();

        var act = () => client.ConvertRecordTimeToOffsetAsync(
            recordTime, (SynchronizerId)"sync2", cancellationToken: TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<NotSupportedException>())
            .Which.Message.Should().Contain("WithRecordTimeOffset").And.Contain("sync2").And.Contain("ConvertRecordTimeToOffsetAsync");
    }

    [Fact]
    public void ConvertRecordTimeToOffsetAsync_rejects_a_default_synchronizer_id_at_the_call()
    {
        var client = FakeLedgerClient.Create().Build();

        var act = () => { _ = client.ConvertRecordTimeToOffsetAsync(DateTimeOffset.UnixEpoch, default); };

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task GetUpdateByHashAsync_returns_the_transaction_staged_for_the_hash_content()
    {
        var transaction = LedgerResults.Transaction("update-1", LedgerOffset.At(5), [], [], new CommandId("cmd-1"));
        var other = LedgerResults.Transaction("update-2", LedgerOffset.At(6), [], [], new CommandId("cmd-2"));
        var client = FakeLedgerClient.Create()
            .WithUpdateByHash(new byte[] { 0x0a, 0x0b }, transaction)
            .WithUpdateByHash(new byte[] { 0x0a, 0x0c }, other)
            .Build();

        var result = await client.GetUpdateByHashAsync(
            new byte[] { 0x0a, 0x0b }, (SubmitterInfo)Alice, cancellationToken: TestContext.Current.CancellationToken);

        result.Should().BeSameAs(transaction);
    }

    [Fact]
    public async Task GetUpdateByHashAsync_for_an_unstaged_hash_throws_descriptive_NotSupportedException()
    {
        var transaction = LedgerResults.Transaction("update-1", LedgerOffset.At(5), [], [], new CommandId("cmd-1"));
        var client = FakeLedgerClient.Create().WithUpdateByHash(new byte[] { 0x0a, 0x0b }, transaction).Build();

        var act = () => client.GetUpdateByHashAsync(
            new byte[] { 0x0a, 0x0c }, (SubmitterInfo)Alice, cancellationToken: TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<NotSupportedException>())
            .Which.Message.Should().Contain("WithUpdateByHash").And.Contain("0A0C").And.Contain("GetUpdateByHashAsync");
    }

    [Fact]
    public void GetUpdateByHashAsync_rejects_an_empty_hash_at_the_call()
    {
        var client = FakeLedgerClient.Create().Build();

        var act = () => { _ = client.GetUpdateByHashAsync(ReadOnlyMemory<byte>.Empty, (SubmitterInfo)Alice); };

        act.Should().Throw<ArgumentException>().Which.ParamName.Should().Be("transactionHash");
    }

    [Fact]
    public void WithUpdateByHash_rejects_an_empty_hash()
    {
        var transaction = LedgerResults.Transaction("update-1", LedgerOffset.At(5), [], [], new CommandId("cmd-1"));

        var act = () => FakeLedgerClient.Create().WithUpdateByHash(ReadOnlyMemory<byte>.Empty, transaction);

        act.Should().Throw<ArgumentException>().Which.ParamName.Should().Be("transactionHash");
    }

    [Fact]
    public async Task GetCompletionByHashAsync_returns_the_result_staged_for_the_hash_content()
    {
        var staged = new CompletionByHashResult(
            new CompletionStreamEvent.CommandAccepted(CompletionAt("cmd-1", 7), "update-1"),
            [new CompletionStreamEvent.CommandRejected(CompletionAt("cmd-0", 3), new CompletionStatus(10, "aborted", "ABORTED", new Dictionary<string, string>()))]);
        var client = FakeLedgerClient.Create()
            .WithCompletionByHash(new byte[] { 0x0a, 0x0b }, staged)
            .WithCompletionByHash(new byte[] { 0x0a, 0x0c }, new CompletionByHashResult(null, []))
            .Build();

        var result = await client.GetCompletionByHashAsync(
            new byte[] { 0x0a, 0x0b }, cancellationToken: TestContext.Current.CancellationToken);

        result.Should().BeSameAs(staged);
    }

    [Fact]
    public async Task GetCompletionByHashAsync_for_an_unstaged_hash_throws_descriptive_NotSupportedException()
    {
        var client = FakeLedgerClient.Create()
            .WithCompletionByHash(new byte[] { 0x0a, 0x0b }, new CompletionByHashResult(null, []))
            .Build();

        var act = () => client.GetCompletionByHashAsync(
            new byte[] { 0x0a, 0x0c }, cancellationToken: TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<NotSupportedException>())
            .Which.Message.Should().Contain("WithCompletionByHash").And.Contain("0A0C").And.Contain("GetCompletionByHashAsync");
    }

    [Fact]
    public void GetCompletionByHashAsync_rejects_an_empty_hash_at_the_call()
    {
        var client = FakeLedgerClient.Create().Build();

        var act = () => { _ = client.GetCompletionByHashAsync(ReadOnlyMemory<byte>.Empty); };

        act.Should().Throw<ArgumentException>().Which.ParamName.Should().Be("transactionHash");
    }

    [Fact]
    public void WithCompletionByHash_rejects_an_empty_hash()
    {
        var act = () => FakeLedgerClient.Create().WithCompletionByHash(ReadOnlyMemory<byte>.Empty, new CompletionByHashResult(null, []));

        act.Should().Throw<ArgumentException>().Which.ParamName.Should().Be("transactionHash");
    }

    [Fact]
    public async Task GetJwksAsync_returns_the_keys_staged_for_the_synchronizer_and_party_in_order()
    {
        var client = FakeLedgerClient.Create()
            .WithJwks(Sync, Alice, ["""{"kty":"OKP","x":"a"}""", """{"kty":"EC","x":"b"}"""])
            .WithJwks(Sync, new Party("bob"), ["""{"kty":"OKP","x":"z"}"""])
            .Build();

        var keys = await client.GetJwksAsync(Sync, Alice, cancellationToken: TestContext.Current.CancellationToken);

        keys.Should().Equal("""{"kty":"OKP","x":"a"}""", """{"kty":"EC","x":"b"}""");
    }

    [Fact]
    public async Task GetJwksAsync_for_a_pair_with_nothing_staged_throws_descriptive_NotSupportedException()
    {
        var client = FakeLedgerClient.Create().WithJwks(Sync, Alice, ["""{"kty":"OKP","x":"a"}"""]).Build();

        var act = () => client.GetJwksAsync(
            (SynchronizerId)"sync2", Alice, cancellationToken: TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<NotSupportedException>())
            .Which.Message.Should().Contain("WithJwks").And.Contain("sync2").And.Contain("alice").And.Contain("GetJwksAsync");
    }

    [Fact]
    public void GetJwksAsync_rejects_a_default_synchronizer_id_at_the_call()
    {
        var client = FakeLedgerClient.Create().Build();

        var act = () => { _ = client.GetJwksAsync(default, Alice); };

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void GetJwksAsync_rejects_a_default_party_at_the_call()
    {
        var client = FakeLedgerClient.Create().Build();

        var act = () => { _ = client.GetJwksAsync(Sync, default); };

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task GetUpdatesPageAsync_serves_first_page_then_the_page_after_the_requested_token()
    {
        var first = new UpdatesPage([], LedgerOffset.At(0), LedgerOffset.At(4), new LedgerPageToken("dG9rZW4y"));
        var second = new UpdatesPage([], LedgerOffset.At(4), LedgerOffset.At(8), null);
        var client = FakeLedgerClient.Create().WithUpdatesPages(first, second).Build();

        var page1 = await client.GetUpdatesPageAsync((SubmitterInfo)Alice, cancellationToken: TestContext.Current.CancellationToken);
        var page2 = await client.GetUpdatesPageAsync((SubmitterInfo)Alice, pageToken: new LedgerPageToken("dG9rZW4y"), cancellationToken: TestContext.Current.CancellationToken);

        page1.Should().Be(first);
        page2.Should().Be(second);
    }

    [Fact]
    public async Task GetUpdatesPageAsync_unstaged_throws_descriptive_NotSupportedException()
    {
        var client = FakeLedgerClient.Create().Build();

        var act = () => client.GetUpdatesPageAsync((SubmitterInfo)Alice, cancellationToken: TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<NotSupportedException>())
            .Which.Message.Should().Contain("WithUpdatesPages");
    }

    [Fact]
    public async Task GetCompletionsAsync_replays_the_staged_completions_after_the_offset()
    {
        var accepted = new CompletionStreamEvent.CommandAccepted(CompletionAt("cmd-1", 7), "update-1");
        var checkpoint = new CompletionStreamEvent.Checkpoint(LedgerOffset.At(8), []);
        var client = FakeLedgerClient.Create().WithCompletionEvents(accepted, checkpoint).Build();

        var events = new List<CompletionStreamEvent>();
        await foreach (var item in client.GetCompletionsAsync([Alice], LedgerOffset.At(7), TestContext.Current.CancellationToken))
        {
            events.Add(item);
        }

        events.Should().Equal(checkpoint);
    }

    [Fact]
    public void GetCompletionsAsync_without_staged_events_throws_descriptive_NotSupportedException()
    {
        var client = FakeLedgerClient.Create().Build();

        var act = () => client.GetCompletionsAsync([Alice]);

        act.Should().Throw<NotSupportedException>().WithMessage("*WithCompletionEvents*");
    }

    private static Completion CompletionAt(string commandId, long offset) => new(
        new CommandId(commandId),
        LedgerOffset.At(offset),
        [Alice],
        new SynchronizerTime("sync-1", DateTimeOffset.UnixEpoch),
        SubmissionId: null,
        UserId: null,
        DeduplicationPeriod: null,
        PaidTrafficCost: 0L,
        TraceContext: null);

    private sealed record IDemoHolding : IDamlInterface
    {
        public static Identifier InterfaceId { get; } = new("iface-pkg", "Token.Api", "IDemoHolding");
        public static string PackageId => "iface-pkg";
        public static string PackageName => "token-api";
        public static Version PackageVersion { get; } = new(0, 1, 0);
        public static DamlTypeDescriptor DamlTypeId { get; } = new(InterfaceId, DamlTypeKind.Interface, PackageName);

        public DamlRecord ToRecord() => DamlRecord.Create();
    }
}
