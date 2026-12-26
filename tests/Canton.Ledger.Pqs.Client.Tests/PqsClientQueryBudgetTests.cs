// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Telemetry;
using Daml.Runtime.Contracts;
using Npgsql;
using Xunit;

namespace Canton.Ledger.Pqs.Client.Tests;

[Collection("PqsClient global ActivitySource")]
public class PqsClientQueryBudgetTests
{
    private const string Prefix =
        "{\"owner\":\"alice\",\"quantity\":\"1\",\"price\":\"2\",\"amount\":\"1\",\"note\":\"";
    private const string Suffix = "\"}";

    private sealed class RowServer
    {
        private readonly IReadOnlyList<(GeneratedText ContractId, GeneratedText Payload)> _rows;

        public RowServer(params (GeneratedText ContractId, GeneratedText Payload)[] rows) => _rows = rows;

        public StreamedPayloadDataReader? Reader { get; private set; }

        public Task<DbDataReader> ExecuteAsync(
            NpgsqlCommand command, CommandBehavior behavior, CancellationToken cancellationToken)
        {
            Reader = new StreamedPayloadDataReader(_rows);
            return Task.FromResult<DbDataReader>(Reader);
        }
    }

    private static PqsClientOptions Options(bool emitPartyAndContractSpanTags = false) =>
        new()
        {
            ConnectionString = "Host=localhost;Database=pqs",
            EmitPartyAndContractSpanTags = emitPartyAndContractSpanTags,
        };

    private static PqsClient ClientWithBudget(RowServer server, int queryBudgetCharacters) =>
        new(
            Options(),
            _ => ValueTask.FromResult(new NpgsqlConnection()),
            logger: null,
            executeReaderAsync: server.ExecuteAsync,
            queryBudgetCharacters: queryBudgetCharacters);

    private static PqsClient ClientWithTheProductionBudget(RowServer server) =>
        new(
            Options(),
            _ => ValueTask.FromResult(new NpgsqlConnection()),
            logger: null,
            executeReaderAsync: server.ExecuteAsync);

    private static GeneratedText Text(string value) => new(value, "x", 0, "");

    private static GeneratedText PayloadOfLength(long totalCharacters) =>
        new(Prefix, "x", totalCharacters - Prefix.Length - Suffix.Length, Suffix);

    private static (GeneratedText ContractId, GeneratedText Payload) RowOf106Characters(string sixCharacterContractId) =>
        (Text(sixCharacterContractId), PayloadOfLength(100));

    private static readonly PqsFilter OwnerFilter = Filter.Field<PqsLedgerEntry>(t => t.Owner, "alice");

    private static readonly Dictionary<string, Func<PqsClient, CancellationToken, Task<int>>> ListReads = new()
    {
        ["list"] = async (client, ct) => (await client.QueryAsync<PqsLedgerEntry>(ct)).Count,
        ["paged list"] = async (client, ct) =>
            (await client.QueryAsync<PqsLedgerEntry>(new PqsPage(limit: 10), ct)).Count,
        ["filtered list"] = async (client, ct) => (await client.QueryAsync<PqsLedgerEntry>(OwnerFilter, ct)).Count,
        ["filtered paged list"] = async (client, ct) =>
            (await client.QueryAsync<PqsLedgerEntry>(OwnerFilter, new PqsPage(limit: 10), ct)).Count,
        ["interface list"] = async (client, ct) =>
            (await client.QueryAsync<ISampleInterface, SampleView>(ct)).Count,
        ["interface paged list"] = async (client, ct) =>
            (await client.QueryAsync<ISampleInterface, SampleView>(new PqsPage(limit: 10), ct)).Count,
    };

    public static TheoryData<string> ListReadNames => new(ListReads.Keys);

    private static readonly Dictionary<string, Func<PqsClient, CancellationToken, Task>> SingleRowReads = new()
    {
        ["query one"] = (client, ct) => client.QueryOneAsync<PqsLedgerEntry>(OwnerFilter, ct),
        ["fetch by id"] = (client, ct) =>
            client.FetchByIdAsync(new ContractId<PqsLedgerEntry>("00cid1"), ct),
        ["interface fetch by id"] = (client, ct) =>
            client.FetchByIdAsync<ISampleInterface, SampleView>(new ContractId<ISampleInterface>("00cid1"), ct),
    };

    public static TheoryData<string> SingleRowReadNames => new(SingleRowReads.Keys);

    [Fact]
    public void The_production_budget_is_64_Mi_characters()
    {
        PqsQueryBudget.Characters.Should().Be(67108864);
    }

    [Theory]
    [MemberData(nameof(ListReadNames))]
    public async Task A_list_query_whose_rows_total_exactly_the_budget_returns_them_all(string readName)
    {
        var server = new RowServer(RowOf106Characters("00cid1"), RowOf106Characters("00cid2"));

        var count = await ListReads[readName](
            ClientWithBudget(server, queryBudgetCharacters: 212), TestContext.Current.CancellationToken);

        count.Should().Be(2);
    }

    [Theory]
    [MemberData(nameof(ListReadNames))]
    public async Task A_list_query_one_character_over_the_budget_throws_and_returns_nothing(string readName)
    {
        var server = new RowServer(RowOf106Characters("00cid1"), RowOf106Characters("00cid2"));

        var act = () => ListReads[readName](
            ClientWithBudget(server, queryBudgetCharacters: 211), TestContext.Current.CancellationToken);

        (await act.Should().ThrowExactlyAsync<ResponseTooLargeException>()).WithMessage(
            "The result of this PQS query is larger than 211 characters, the most one query may read. "
            + "Read it in pages with PqsPage.");
    }

    [Fact]
    public async Task Each_call_has_its_own_budget()
    {
        var server = new RowServer(RowOf106Characters("00cid1"), RowOf106Characters("00cid2"));
        var client = ClientWithBudget(server, queryBudgetCharacters: 212);

        var first = await client.QueryAsync<PqsLedgerEntry>(new PqsPage(limit: 2), TestContext.Current.CancellationToken);
        var second = await client.QueryAsync<PqsLedgerEntry>(
            new PqsPage(limit: 2, offset: 2), TestContext.Current.CancellationToken);

        first.Should().HaveCount(2);
        second.Should().HaveCount(2);
    }

    [Fact]
    public async Task Contract_id_characters_count_so_contract_ids_alone_can_cross_the_budget()
    {
        var contractId = new GeneratedText("00", "c", 4L * 1024 * 1024 * 1024, "");
        var server = new RowServer((contractId, PayloadOfLength(100)));

        var act = () => ClientWithBudget(server, queryBudgetCharacters: 1000)
            .QueryAsync<PqsLedgerEntry>(TestContext.Current.CancellationToken);

        (await act.Should().ThrowExactlyAsync<ResponseTooLargeException>()).WithMessage(
            "The result of this PQS query is larger than 1000 characters, the most one query may read. "
            + "Read it in pages with PqsPage.");
        contractId.CharactersProduced.Should().BeLessThanOrEqualTo(1001);
        server.Reader!.ContractIdMaterializations.Should().Be(0);
    }

    [Fact]
    public async Task A_result_over_the_production_budget_is_refused_after_reading_at_most_one_character_past_it()
    {
        var payloads = Enumerable.Range(0, 5).Select(_ => PayloadOfLength(16_777_216)).ToArray();
        var server = new RowServer(payloads.Select((payload, index) => (Text($"00cid{index}"), payload)).ToArray());

        var act = () => ClientWithTheProductionBudget(server)
            .QueryAsync<PqsLedgerEntry>(TestContext.Current.CancellationToken);

        (await act.Should().ThrowExactlyAsync<ResponseTooLargeException>()).WithMessage(
            "The result of this PQS query is larger than 67108864 characters, the most one query may read. "
            + "Read it in pages with PqsPage.");
        payloads.Sum(payload => payload.CharactersProduced).Should().BeLessThanOrEqualTo(67108865 - 24);
        server.Reader!.PayloadMaterializations.Should().Be(0);
        server.Reader.RowsRead.Should().Be(4);
    }

    [Fact]
    public async Task A_payload_over_the_row_limit_throws_JsonException_when_the_remaining_budget_is_that_limit()
    {
        var server = new RowServer((Text("00cid1"), PayloadOfLength(16_777_217)));

        var act = () => ClientWithBudget(server, queryBudgetCharacters: 16_777_222)
            .QueryAsync<PqsLedgerEntry>(TestContext.Current.CancellationToken);

        (await act.Should().ThrowExactlyAsync<JsonException>()).WithMessage(
            "JSON input exceeds the maximum supported JSON input size of 16777216 characters");
    }

    [Fact]
    public async Task A_payload_that_exhausts_a_remaining_budget_below_the_row_limit_throws_ResponseTooLargeException()
    {
        var server = new RowServer((Text("00cid1"), PayloadOfLength(16_777_217)));

        var act = () => ClientWithBudget(server, queryBudgetCharacters: 16_777_221)
            .QueryAsync<PqsLedgerEntry>(TestContext.Current.CancellationToken);

        (await act.Should().ThrowExactlyAsync<ResponseTooLargeException>()).WithMessage(
            "The result of this PQS query is larger than 16777221 characters, the most one query may read. "
            + "Read it in pages with PqsPage.");
    }

    [Fact]
    public async Task A_query_that_crosses_the_budget_reads_no_further_row()
    {
        var server = new RowServer(
            RowOf106Characters("00cid1"), RowOf106Characters("00cid2"), RowOf106Characters("00cid3"));

        var act = () => ClientWithBudget(server, queryBudgetCharacters: 150)
            .QueryAsync<PqsLedgerEntry>(TestContext.Current.CancellationToken);

        await act.Should().ThrowExactlyAsync<ResponseTooLargeException>();
        server.Reader!.RowsRead.Should().Be(2);
    }

    [Theory]
    [MemberData(nameof(SingleRowReadNames))]
    public async Task A_single_row_read_refuses_an_oversized_contract_id_without_reading_it_whole(string readName)
    {
        var contractId = new GeneratedText("00", "c", 4L * 1024 * 1024 * 1024, "");
        var server = new RowServer((contractId, PayloadOfLength(100)));

        var act = () => SingleRowReads[readName](
            ClientWithBudget(server, queryBudgetCharacters: 1000), TestContext.Current.CancellationToken);

        await act.Should().ThrowExactlyAsync<ResponseTooLargeException>();
        contractId.CharactersProduced.Should().BeLessThanOrEqualTo(1001);
        server.Reader!.ContractIdMaterializations.Should().Be(0);
    }

    [Fact]
    public async Task A_query_that_crosses_the_budget_records_the_error_on_the_activity_without_its_message()
    {
        using var capture = ActivityCapture.Of(LedgerActivitySourceNames.PqsClient);
        var server = new RowServer(RowOf106Characters("00cid1"));

        var act = () => ClientWithBudget(server, queryBudgetCharacters: 100)
            .QueryAsync<PqsLedgerEntry>(TestContext.Current.CancellationToken);

        await act.Should().ThrowExactlyAsync<ResponseTooLargeException>();
        var activity = capture.Activities.Should().ContainSingle(a => a.OperationName == "PqsQuery").Subject;
        activity.Status.Should().Be(ActivityStatusCode.Error);
        activity.StatusDescription.Should().Be("ResponseTooLargeException");
        activity.GetTagItem(ActivityExtensions.ErrorType).Should().Be(
            "Canton.Ledger.Abstractions.ResponseTooLargeException");
    }
}
