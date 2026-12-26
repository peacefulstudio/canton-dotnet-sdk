// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Data;
using System.Data.Common;
using System.Text.Json;
using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Daml.Runtime.Contracts;
using Npgsql;
using Xunit;

namespace Canton.Ledger.Pqs.Client.Tests;

[Collection("PqsClient global ActivitySource")]
public class PqsClientBoundedPayloadReadTests
{
    private const long PayloadCharacterLimit = 16_777_216;
    private const string Prefix =
        "{\"owner\":\"alice\",\"quantity\":\"1\",\"price\":\"2\",\"amount\":\"1\",\"note\":\"";
    private const string Suffix = "\"}";

    private sealed class StreamingPqsServer
    {
        private readonly GeneratedText _payload;

        public StreamingPqsServer(GeneratedText payload) => _payload = payload;

        public StreamedPayloadDataReader? Reader { get; private set; }

        public List<CommandBehavior> Behaviors { get; } = [];

        public Task<DbDataReader> ExecuteAsync(
            NpgsqlCommand command, CommandBehavior behavior, CancellationToken cancellationToken)
        {
            Behaviors.Add(behavior);
            Reader = new StreamedPayloadDataReader("00cid1", _payload);
            return Task.FromResult<DbDataReader>(Reader);
        }
    }

    private static PqsClient ClientBackedBy(StreamingPqsServer server) =>
        new(
            new PqsClientOptions { ConnectionString = "Host=localhost;Database=pqs" },
            _ => ValueTask.FromResult(new NpgsqlConnection()),
            logger: null,
            executeReaderAsync: server.ExecuteAsync);

    private static GeneratedText PayloadOfLength(long totalCharacters, string unit)
    {
        var remainder = totalCharacters - Prefix.Length - Suffix.Length;
        var unitCount = remainder / unit.Length;
        var leftover = (int)(remainder % unit.Length);
        return new GeneratedText(Prefix, unit, unitCount, new string('x', leftover) + Suffix);
    }

    private static readonly PqsFilter OwnerFilter = Filter.Field<PqsLedgerEntry>(t => t.Owner, "alice");

    private static readonly Dictionary<string, Func<PqsClient, CancellationToken, Task>> Reads = new()
    {
        ["list"] = (client, ct) => client.QueryAsync<PqsLedgerEntry>(ct),
        ["paged list"] = (client, ct) => client.QueryAsync<PqsLedgerEntry>(new PqsPage(limit: 10), ct),
        ["filtered list"] = (client, ct) => client.QueryAsync<PqsLedgerEntry>(OwnerFilter, ct),
        ["filtered paged list"] = (client, ct) =>
            client.QueryAsync<PqsLedgerEntry>(OwnerFilter, new PqsPage(limit: 10), ct),
        ["interface list"] = (client, ct) => client.QueryAsync<ISampleInterface, SampleView>(ct),
        ["interface paged list"] = (client, ct) =>
            client.QueryAsync<ISampleInterface, SampleView>(new PqsPage(limit: 10), ct),
        ["query one"] = (client, ct) => client.QueryOneAsync<PqsLedgerEntry>(OwnerFilter, ct),
        ["fetch by id"] = (client, ct) =>
            client.FetchByIdAsync(new ContractId<PqsLedgerEntry>("00cid1"), ct),
        ["interface fetch by id"] = (client, ct) =>
            client.FetchByIdAsync<ISampleInterface, SampleView>(new ContractId<ISampleInterface>("00cid1"), ct),
    };

    public static TheoryData<string> ReadNames => new(Reads.Keys);

    [Theory]
    [MemberData(nameof(ReadNames))]
    public async Task Every_read_asks_the_provider_for_sequential_access_so_the_row_is_never_buffered(string readName)
    {
        var server = new StreamingPqsServer(PayloadOfLength(1024, "x"));

        await Reads[readName](ClientBackedBy(server), TestContext.Current.CancellationToken);

        server.Behaviors.Should().ContainSingle().Which.Should().Be(CommandBehavior.SequentialAccess);
    }

    [Fact]
    public async Task QueryAsync_accepts_a_payload_of_exactly_16_Mi_characters()
    {
        var server = new StreamingPqsServer(PayloadOfLength(PayloadCharacterLimit, "x"));

        var contracts = await ClientBackedBy(server).QueryAsync<PqsLedgerEntry>(TestContext.Current.CancellationToken);

        contracts.Should().ContainSingle().Which.Data.Note.Should().HaveLength(16_777_216 - Prefix.Length - Suffix.Length);
    }

    [Fact]
    public async Task QueryAsync_refuses_a_payload_one_character_over_16_Mi()
    {
        var server = new StreamingPqsServer(PayloadOfLength(PayloadCharacterLimit + 1, "x"));

        var act = () => ClientBackedBy(server).QueryAsync<PqsLedgerEntry>(TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<JsonException>();
    }

    [Theory]
    [MemberData(nameof(ReadNames))]
    public async Task Every_read_stops_consuming_an_oversized_payload_at_the_limit(string readName)
    {
        var payload = PayloadOfLength(4L * 1024 * 1024 * 1024, "x");
        var server = new StreamingPqsServer(payload);

        var act = () => Reads[readName](ClientBackedBy(server), TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<JsonException>();
        payload.CharactersProduced.Should().BeLessThanOrEqualTo(16_777_217);
        server.Reader!.PayloadMaterializations.Should().Be(0);
    }

    [Fact]
    public async Task QueryAsync_counts_UTF16_code_units_so_a_surrogate_pair_costs_two()
    {
        var emoji = "\U0001F600";
        var server = new StreamingPqsServer(PayloadOfLength(PayloadCharacterLimit, emoji));

        var contracts = await ClientBackedBy(server).QueryAsync<PqsLedgerEntry>(TestContext.Current.CancellationToken);

        contracts.Should().ContainSingle().Which.Data.Note.Should().HaveLength(16_777_216 - Prefix.Length - Suffix.Length);
    }

    [Fact]
    public async Task QueryAsync_refuses_a_payload_whose_code_points_fit_but_whose_UTF16_code_units_do_not()
    {
        var emoji = "\U0001F600";
        var payload = PayloadOfLength(PayloadCharacterLimit + 2, emoji);
        var server = new StreamingPqsServer(payload);

        var act = () => ClientBackedBy(server).QueryAsync<PqsLedgerEntry>(TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<JsonException>();
        payload.CharactersProduced.Should().BeLessThanOrEqualTo(16_777_217);
    }

    [Fact]
    public async Task QueryAsync_stops_reading_a_payload_when_cancelled_mid_read()
    {
        using var cancellation = new CancellationTokenSource();
        var payload = new GeneratedText(Prefix, "x", 4L * 1024 * 1024 * 1024, Suffix)
        {
            AfterRead = produced =>
            {
                if (produced >= 100_000)
                    cancellation.Cancel();
            },
        };
        var server = new StreamingPqsServer(payload);

        var act = () => ClientBackedBy(server).QueryAsync<PqsLedgerEntry>(cancellation.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        payload.CharactersProduced.Should().BeLessThan(1_000_000);
    }
}
