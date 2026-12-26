// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Runtime.Serialization;
using System.Text.Json;
using System.Net;
using System.Text;
using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Testing.Helpers;
using Daml.Runtime;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using Daml.Runtime.Streams;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Xunit;
using RuntimeIdentifier = Daml.Runtime.Data.Identifier;

namespace Canton.Ledger.Rest.Client.Tests;

public sealed class RestLedgerClientWindowLoopTests : IDisposable
{
    private static readonly Party Alice = new("party::alice");

    private readonly List<StubHttpClientFactory> _factories = [];

    public void Dispose()
    {
        foreach (var factory in _factories)
        {
            factory.Dispose();
        }
    }

    private sealed record TestTemplate : ITemplate, IDamlRecord<TestTemplate>
    {
        public static RuntimeIdentifier TemplateId { get; } = new("pkg", "Module", "WindowLoopTemplate");
        public static string PackageId => "pkg";
        public static string PackageName => "pkg-name";
        public static Version PackageVersion { get; } = new(0, 1, 0);
        public static DamlTypeDescriptor DamlTypeId { get; } = new(TemplateId, DamlTypeKind.Template, PackageName);
        public DamlRecord ToRecord() => new(TemplateId, [new DamlField("owner", Alice.ToDamlValue())]);

        public static DamlRecord __ReadDamlLfJson(JsonElement json, DamlLfJsonDecodeContext context) =>
            TestRecordReader.Read(json, context);

        public static TestTemplate FromRecord(DamlRecord record) => new();
    }

    private RestLedgerClient ClientWith(
        RecordingHttpHandler transport,
        long? windowLimit = null,
        TimeSpan? windowIdleTimeout = null,
        ILogger<RestLedgerClient>? logger = null,
        TimeProvider? timeProvider = null,
        bool emitPartyAndContractSpanTags = false)
    {
        var options = new RestLedgerClientOptions
        {
            HttpAddress = "http://localhost:7575",
            EmitPartyAndContractSpanTags = emitPartyAndContractSpanTags,
        };
        if (windowLimit is { } limit)
        {
            options.StreamWindowLimit = limit;
        }

        if (windowIdleTimeout is { } idleTimeout)
        {
            options.StreamWindowIdleTimeout = idleTimeout;
        }

        var factory = new StubHttpClientFactory(transport);
        _factories.Add(factory);
        return new RestLedgerClient(factory, Options.Create(options), logger, timeProvider);
    }

    private const string OffsetPlaceholder = "OFFSET";

    private const string TransactionEntry =
        """{"update": {"Transaction": {"value": {"offset": "OFFSET", "synchronizerId": "sync-1", "events": [{"CreatedEvent": {"offset": "OFFSET", "contractId": "00holding-OFFSET", "packageName": "pkg-name", "templateId": {"packageId": "pkg", "moduleName": "Module", "entityName": "WindowLoopTemplate"}, "createArgument": {}, "witnessParties": ["party::alice"]}}]}}}}""";

    private const string CheckpointEntry =
        """{"update": {"OffsetCheckpoint": {"value": {"offset": "OFFSET"}}}}""";

    private const string CompletionEntry =
        """{"completionResponse": {"Completion": {"value": {"commandId": "cmd-OFFSET", "updateId": "update-OFFSET", "offset": "OFFSET", "actAs": ["party::alice"], "status": {"code": 0}}}}}""";

    private const string CompletionCheckpointEntry =
        """{"completionResponse": {"OffsetCheckpoint": {"value": {"offset": "OFFSET"}}}}""";

    private static string TransactionWindow(params string[] offsets) => Window(TransactionEntry, offsets);

    private static string CheckpointWindow(params string[] offsets) => Window(CheckpointEntry, offsets);

    private static string CompletionWindow(params string[] offsets) => Window(CompletionEntry, offsets);

    private static string CompletionCheckpointWindow(params string[] offsets) =>
        Window(CompletionCheckpointEntry, offsets);

    private static string Window(string entry, params string[] offsets) =>
        "[" + string.Join(",", offsets.Select(
            offset => entry.Replace(OffsetPlaceholder, offset, StringComparison.Ordinal))) + "]";

    [Fact]
    public async Task SubscribeAsync_re_POSTs_the_next_window_from_the_last_observed_offset()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, TransactionWindow("11")),
            (HttpStatusCode.OK, CheckpointWindow("12")));
        var client = ClientWith(transport);
        using var cancellation = new CancellationTokenSource();

        var observed = new List<ContractStreamEvent<TestTemplate>>();
        var drain = async () =>
        {
            await foreach (var streamEvent in client.SubscribeAsync<TestTemplate>(
                Alice, LedgerOffset.At(5), toOffset: null, cancellation.Token))
            {
                observed.Add(streamEvent);
                if (observed.Count == 2)
                {
                    await cancellation.CancelAsync();
                }
            }
        };

        await drain.Should().ThrowAsync<OperationCanceledException>();
        transport.Requests.Should().HaveCount(2);
        transport.Requests[0].Body.Should().Contain("\"beginExclusive\":\"5\"");
        transport.Requests[1].Body.Should().Contain("\"beginExclusive\":\"11\"");
    }

    [Fact]
    public async Task SubscribeAsync_sends_the_window_limit_and_idle_timeout_on_every_request()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, TransactionWindow("11")),
            (HttpStatusCode.OK, TransactionWindow("12")));
        var client = ClientWith(transport);
        using var cancellation = new CancellationTokenSource();

        await DrainUntilAsync(
            client.SubscribeAsync<TestTemplate>(Alice, LedgerOffset.At(5), toOffset: null, cancellation.Token),
            cancellation,
            stopAfter: 2);

        transport.Requests.Should().HaveCount(2);
        transport.Requests.Should().OnlyContain(
            request => request.PathAndQuery == "/v2/updates?limit=200&stream_idle_timeout_ms=250");
    }

    [Fact]
    public async Task SubscribeAsync_opens_no_further_window_once_the_caller_cancels()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, TransactionWindow("11")),
            (HttpStatusCode.OK, TransactionWindow("12")));
        var client = ClientWith(transport);
        using var cancellation = new CancellationTokenSource();

        var observed = await DrainUntilAsync(
            client.SubscribeAsync<TestTemplate>(Alice, LedgerOffset.At(5), toOffset: null, cancellation.Token),
            cancellation,
            stopAfter: 1);

        observed.Should().ContainSingle();
        transport.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task SubscribeAsync_ends_with_a_terminal_StreamError_when_a_later_window_answers_413()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, TransactionWindow("11")),
            (HttpStatusCode.RequestEntityTooLarge, """{"message": "too many results"}"""));
        var client = ClientWith(transport);

        var observed = new List<ContractStreamEvent<TestTemplate>>();
        await foreach (var streamEvent in client.SubscribeAsync<TestTemplate>(
            Alice, LedgerOffset.At(5), toOffset: null, TestContext.Current.CancellationToken))
        {
            observed.Add(streamEvent);
        }

        observed.Should().HaveCount(2);
        observed[0].Should().BeOfType<ContractStreamEvent<TestTemplate>.Created>();
        var error = observed[1].Should().BeOfType<ContractStreamEvent<TestTemplate>.StreamError>().Subject;
        error.Status.Should().Be(new TransportStatus.Http(HttpStatusCode.RequestEntityTooLarge));
        error.Message.Should().Contain(nameof(RestLedgerClientOptions.StreamWindowLimit));
    }

    public static TheoryData<string, string> WindowCharsetsTheRuntimeReads() =>
        new()
        {
            { "utf-8", "utf-8" },
            { "UTF-8", "utf-8" },
            { "\"utf-8\"", "utf-8" },
            { "\"UTF-8\"", "utf-8" },
            { "utf-16", "utf-16" },
            { "\"utf-16\"", "utf-16" },
        };

    public static TheoryData<string> WindowCharsetsTheRuntimeRefuses() =>
        ["bogus-charset", "\"bogus-charset\"", "\"\"", "'utf-8'", "\" utf-8\""];

    [Theory]
    [MemberData(nameof(WindowCharsetsTheRuntimeReads))]
    public async Task SubscribeAsync_keeps_the_stream_open_when_a_window_declares_a_character_set_the_runtime_reads(
        string declaredCharset, string encodingOfTheBody)
    {
        var transport = new RecordingHttpHandler().WithBinaryResponse(
            HttpStatusCode.OK,
            Encoding.GetEncoding(encodingOfTheBody).GetBytes(TransactionWindow("7")),
            $"application/json; charset={declaredCharset}");
        var client = ClientWith(transport);
        using var cancellation = new CancellationTokenSource();

        var observed = await DrainUntilAsync(
            client.SubscribeAsync<TestTemplate>(Alice, LedgerOffset.At(5), toOffset: null, cancellation.Token),
            cancellation,
            stopAfter: 1);

        observed.Should().ContainSingle().Which.Should().BeOfType<ContractStreamEvent<TestTemplate>.Created>();
    }

    [Theory]
    [MemberData(nameof(WindowCharsetsTheRuntimeRefuses))]
    public async Task SubscribeAsync_ends_with_a_terminal_StreamError_when_a_window_declares_a_character_set_the_runtime_refuses(
        string declaredCharset)
    {
        var transport = new RecordingHttpHandler().WithBinaryResponse(
            HttpStatusCode.OK, "[]"u8.ToArray(), $"application/json; charset={declaredCharset}");
        var client = ClientWith(transport);

        var observed = new List<ContractStreamEvent<TestTemplate>>();
        await foreach (var streamEvent in client.SubscribeAsync<TestTemplate>(
            Alice, LedgerOffset.At(5), toOffset: null, TestContext.Current.CancellationToken))
        {
            observed.Add(streamEvent);
        }

        var error = observed.Should().ContainSingle().Which
            .Should().BeOfType<ContractStreamEvent<TestTemplate>.StreamError>().Subject;
        error.Status.Should().Be(new TransportStatus.UndecodableBody());
        error.Message.Should().Be(
            "Could not read the stream window response body: Malformed response from ledger: "
            + $"The response declares the character set '{declaredCharset}', which this runtime does not know.");
    }

    [Fact]
    public async Task SubscribeAsync_yields_nothing_for_an_empty_window_and_reopens_the_next_one_at_the_same_offset()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, "[]"),
            (HttpStatusCode.OK, TransactionWindow("7")));
        var client = ClientWith(transport);
        using var cancellation = new CancellationTokenSource();

        var observed = await DrainUntilAsync(
            client.SubscribeAsync<TestTemplate>(Alice, LedgerOffset.At(5), toOffset: null, cancellation.Token),
            cancellation,
            stopAfter: 1);

        observed.Should().ContainSingle().Which.Should().BeOfType<ContractStreamEvent<TestTemplate>.Created>();
        transport.Requests.Should().HaveCount(2);
        transport.Requests[1].Body.Should().Contain("\"beginExclusive\":\"5\"");
    }

    [Fact]
    public async Task SubscribeAsync_relays_the_participant_OffsetCheckpoint_and_resumes_from_it()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, CheckpointWindow("9")),
            (HttpStatusCode.OK, TransactionWindow("10")));
        var client = ClientWith(transport);
        using var cancellation = new CancellationTokenSource();

        var observed = await DrainUntilAsync(
            client.SubscribeAsync<TestTemplate>(Alice, LedgerOffset.At(5), toOffset: null, cancellation.Token),
            cancellation,
            stopAfter: 2);

        observed[0].Should().BeOfType<ContractStreamEvent<TestTemplate>.Checkpoint>()
            .Which.Offset.Value.Should().Be(9L);
        observed[1].Should().BeOfType<ContractStreamEvent<TestTemplate>.Created>();
        transport.Requests[1].Body.Should().Contain("\"beginExclusive\":\"9\"");
    }

    [Fact]
    public async Task SubscribeAsync_pages_a_bounded_range_wider_than_the_window_limit()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, TransactionWindow("6", "7")),
            (HttpStatusCode.OK, TransactionWindow("8")),
            (HttpStatusCode.OK, "[]"));
        var client = ClientWith(transport, windowLimit: 2);

        var observed = new List<ContractStreamEvent<TestTemplate>>();
        await foreach (var streamEvent in client.SubscribeAsync<TestTemplate>(
            Alice, LedgerOffset.At(5), LedgerOffset.At(100), TestContext.Current.CancellationToken))
        {
            observed.Add(streamEvent);
        }

        observed.Should().HaveCount(3);
        transport.Requests.Should().HaveCount(3);
        transport.Requests[1].Body.Should().Contain("\"beginExclusive\":\"7\"");
        transport.Requests.Should().OnlyContain(request => request.Body!.Contains("\"endInclusive\":\"100\""));
    }

    [Fact]
    public async Task SubscribeAsync_stops_a_bounded_range_at_the_end_offset()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, TransactionWindow("6", "7")));
        var client = ClientWith(transport, windowLimit: 2);

        var observed = new List<ContractStreamEvent<TestTemplate>>();
        await foreach (var streamEvent in client.SubscribeAsync<TestTemplate>(
            Alice, LedgerOffset.At(5), LedgerOffset.At(7), TestContext.Current.CancellationToken))
        {
            observed.Add(streamEvent);
        }

        observed.Should().HaveCount(2);
        transport.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task SubscribeAsync_reopens_a_bounded_range_after_a_short_window_that_stops_before_the_end_offset()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, TransactionWindow("10")),
            (HttpStatusCode.OK, TransactionWindow("20")),
            (HttpStatusCode.OK, "[]"));
        var client = ClientWith(transport);

        var observed = new List<ContractStreamEvent<TestTemplate>>();
        await foreach (var streamEvent in client.SubscribeAsync<TestTemplate>(
            Alice, LedgerOffset.At(5), LedgerOffset.At(100), TestContext.Current.CancellationToken))
        {
            observed.Add(streamEvent);
        }

        observed.Should().HaveCount(2);
        transport.Requests.Should().HaveCount(3);
        transport.Requests[1].Body.Should().Contain("\"beginExclusive\":\"10\"");
        transport.Requests[2].Body.Should().Contain("\"beginExclusive\":\"20\"");
    }

    [Fact]
    public async Task SubscribeAsync_ends_a_bounded_range_on_an_empty_window_below_the_end_offset()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, "[]");
        var client = ClientWith(transport);

        var observed = new List<ContractStreamEvent<TestTemplate>>();
        await foreach (var streamEvent in client.SubscribeAsync<TestTemplate>(
            Alice, LedgerOffset.At(5), LedgerOffset.At(100), TestContext.Current.CancellationToken))
        {
            observed.Add(streamEvent);
        }

        observed.Should().BeEmpty();
        transport.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task SubscribeAsync_sends_no_idle_timeout_on_the_windows_of_a_bounded_range()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, TransactionWindow("10")),
            (HttpStatusCode.OK, "[]"));
        var client = ClientWith(transport);

        await foreach (var _ in client.SubscribeAsync<TestTemplate>(
            Alice, LedgerOffset.At(5), LedgerOffset.At(100), TestContext.Current.CancellationToken))
        {
        }

        transport.Requests.Should().HaveCount(2);
        transport.Requests.Should().OnlyContain(request => request.PathAndQuery == "/v2/updates?limit=200");
    }

    [Fact]
    public async Task SubscribeAsync_ends_with_a_terminal_StreamError_when_a_window_carries_no_offset_to_resume_from()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK, TransactionWindow("not-a-number"));
        var client = ClientWith(transport);

        var observed = new List<ContractStreamEvent<TestTemplate>>();
        await foreach (var streamEvent in client.SubscribeAsync<TestTemplate>(
            Alice, LedgerOffset.At(5), toOffset: null, TestContext.Current.CancellationToken))
        {
            observed.Add(streamEvent);
        }

        observed[^1].Should().BeOfType<ContractStreamEvent<TestTemplate>.StreamError>()
            .Which.Message.Should().Contain("re-read what was just delivered");
        transport.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task SubscribeAsync_follows_an_open_ended_tail_for_the_interface_typed_overload()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, TransactionWindow("11")),
            (HttpStatusCode.OK, TransactionWindow("12")));
        var client = ClientWith(transport);
        using var cancellation = new CancellationTokenSource();

        var observed = await DrainUntilAsync(
            client.SubscribeAsync<IViewedInterfaceMarker, ViewedInterfaceView>(
                new ViewDescriptor<IViewedInterfaceMarker, ViewedInterfaceView>(),
                Alice,
                LedgerOffset.At(5),
                toOffset: null,
                cancellation.Token),
            cancellation,
            stopAfter: 2);

        observed.Should().HaveCount(2);
        transport.Requests.Should().HaveCount(2);
        transport.Requests[1].Body.Should().Contain("\"beginExclusive\":\"11\"");
    }

    private const string ActiveContractEntry =
        """{"contractEntry": {"JsActiveContract": {"createdEvent": {"offset": "3", "contractId": "OFFSET", "packageName": "pkg-name", "templateId": {"packageId": "pkg", "moduleName": "Module", "entityName": "WindowLoopTemplate"}, "createArgument": {}, "witnessParties": ["party::alice"]}, "synchronizerId": "sync-1"}}}""";

    private static string ActiveContractsPage(string? nextPageToken, params string[] contractIds)
    {
        var nextPageTokenField = nextPageToken is null ? "" : $", \"nextPageToken\": \"{nextPageToken}\"";
        return "{\"activeAtOffset\": 9, \"activeContracts\": " + Window(ActiveContractEntry, contractIds) +
            nextPageTokenField + "}";
    }

    private async Task<List<AcsSnapshotEntry<TestTemplate>>> SnapshotAsync(
        RecordingHttpHandler transport, long? windowLimit = null)
    {
        var client = ClientWith(transport, windowLimit);
        var entries = new List<AcsSnapshotEntry<TestTemplate>>();
        await foreach (var entry in client.SubscribeActiveAsync<TestTemplate>(
            Alice, LedgerOffset.At(9), cancellationToken: TestContext.Current.CancellationToken))
        {
            entries.Add(entry);
        }

        return entries;
    }

    private static string[] CreatedContractIds(IEnumerable<AcsSnapshotEntry<TestTemplate>> entries) =>
        [.. entries.OfType<AcsSnapshotEntry<TestTemplate>.Created>().Select(created => created.ContractId.Value)];

    [Fact]
    public async Task SubscribeActiveAsync_follows_the_page_token_until_a_page_carries_none()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, ActiveContractsPage("page-2", "00a", "00b")),
            (HttpStatusCode.OK, ActiveContractsPage("page-3", "00c", "00d")),
            (HttpStatusCode.OK, ActiveContractsPage(nextPageToken: null, "00e")));

        var entries = await SnapshotAsync(transport, windowLimit: 2);

        CreatedContractIds(entries).Should().Equal("00a", "00b", "00c", "00d", "00e");
        entries.Should().HaveCount(6);
        entries[^1].Should().BeOfType<AcsSnapshotEntry<TestTemplate>.Checkpoint>()
            .Which.Resume.Offset.Value.Should().Be(9L);
        transport.Requests.Should().HaveCount(3);
        transport.Requests.Select(request => request.PathAndQuery).Should().AllBe("/v2/state/active-contracts-page");
        transport.Requests[0].Body.Should().NotContain("pageToken");
        transport.Requests[1].Body.Should().Contain("\"pageToken\":\"page-2\"");
        transport.Requests[2].Body.Should().Contain("\"pageToken\":\"page-3\"");
    }

    [Fact]
    public async Task SubscribeActiveAsync_ends_with_a_StreamError_when_the_participant_repeats_a_page_token()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, ActiveContractsPage("stuck", "00a")),
            (HttpStatusCode.OK, ActiveContractsPage("stuck", "00b")));

        var entries = await SnapshotAsync(transport);

        CreatedContractIds(entries).Should().Equal("00a", "00b");
        entries[^1].Should().BeOfType<AcsSnapshotEntry<TestTemplate>.StreamError>()
            .Which.Message.Should().Be(
                "The active-contracts snapshot is not progressing: the participant returned the page token " +
                "'stuck' that was already used earlier in this snapshot.");
        entries.OfType<AcsSnapshotEntry<TestTemplate>.Checkpoint>().Should().BeEmpty();
        transport.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task SubscribeActiveAsync_ends_with_a_StreamError_after_10000_pages_that_keep_naming_a_new_token()
    {
        var pages = Enumerable.Range(1, 10_001)
            .Select(page => (HttpStatusCode.OK, ActiveContractsPage($"page-{page}")))
            .ToArray();
        var transport = new RecordingHttpHandler().WithResponseSequence(pages);

        var entries = await SnapshotAsync(transport);

        entries.Should().ContainSingle().Which.Should().BeOfType<AcsSnapshotEntry<TestTemplate>.StreamError>()
            .Which.Message.Should().Be(
                "The active-contracts snapshot did not complete after 10000 pages; ending it instead of " +
                "following an unbounded page-token stream.");
        transport.Requests.Should().HaveCount(10_000);
    }

    [Fact]
    public async Task SubscribeActiveAsync_requests_every_page_at_the_same_offset_and_page_size()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, ActiveContractsPage("page-2", "00a")),
            (HttpStatusCode.OK, ActiveContractsPage(nextPageToken: null, "00b")));

        await SnapshotAsync(transport, windowLimit: 1);

        transport.Requests.Should().HaveCount(2).And.AllSatisfy(request =>
        {
            request.Body.Should().Contain("\"activeAtOffset\":\"9\"");
            request.Body.Should().Contain("\"maxPageSize\":1");
        });
    }

    [Fact]
    public async Task SubscribeActiveAsync_sends_the_default_window_limit_as_the_page_size()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK, ActiveContractsPage(nextPageToken: null));

        await SnapshotAsync(transport);

        transport.Requests.Should().ContainSingle().Which.Body.Should().Contain("\"maxPageSize\":200");
    }

    [Fact]
    public async Task SubscribeActiveAsync_ends_an_empty_snapshot_with_its_checkpoint_after_one_page()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK, """{"activeAtOffset": 9, "activeContracts": [], "nextPageToken": null}""");

        var entries = await SnapshotAsync(transport);

        entries.Should().ContainSingle().Which.Should().BeOfType<AcsSnapshotEntry<TestTemplate>.Checkpoint>()
            .Which.Resume.Offset.Value.Should().Be(9L);
        transport.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task SubscribeActiveAsync_reads_a_page_without_an_activeContracts_field_as_empty()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, """{"activeAtOffset": 9}""");

        var entries = await SnapshotAsync(transport);

        entries.Should().ContainSingle().Which.Should().BeOfType<AcsSnapshotEntry<TestTemplate>.Checkpoint>();
    }

    [Fact]
    public async Task SubscribeActiveAsync_treats_an_empty_page_token_as_the_last_page()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, ActiveContractsPage(nextPageToken: "", "00a")),
            (HttpStatusCode.OK, ActiveContractsPage(nextPageToken: null, "00unrequested")));

        var entries = await SnapshotAsync(transport);

        CreatedContractIds(entries).Should().Equal("00a");
        transport.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task SubscribeActiveAsync_ends_with_a_StreamError_and_no_checkpoint_when_a_later_page_fails()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, ActiveContractsPage("page-2", "00a", "00b")),
            (HttpStatusCode.BadRequest, """{"code": "INVALID_ARGUMENT", "cause": "page token expired"}"""),
            (HttpStatusCode.OK, ActiveContractsPage(nextPageToken: null, "00unrequested")));

        var entries = await SnapshotAsync(transport, windowLimit: 2);

        CreatedContractIds(entries).Should().Equal("00a", "00b");
        entries.Should().HaveCount(3);
        entries[^1].Should().BeOfType<AcsSnapshotEntry<TestTemplate>.StreamError>()
            .Which.Status.Should().Be(new TransportStatus.Http(HttpStatusCode.BadRequest));
        entries.OfType<AcsSnapshotEntry<TestTemplate>.Checkpoint>().Should().BeEmpty();
        transport.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task SubscribeActiveAsync_ends_with_a_StreamError_when_a_page_body_cannot_be_decoded()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, ActiveContractsPage("page-2", "00a")),
            (HttpStatusCode.OK, "[]"));

        var entries = await SnapshotAsync(transport, windowLimit: 1);

        CreatedContractIds(entries).Should().Equal("00a");
        entries[^1].Should().BeOfType<AcsSnapshotEntry<TestTemplate>.StreamError>()
            .Which.Status.Should().Be(new TransportStatus.UndecodableBody());
    }

    [Fact]
    public async Task SubscribeActiveAsync_at_ledger_begin_answers_the_empty_snapshot_without_a_request()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK, ActiveContractsPage(nextPageToken: null, "00at-ledger-end"));
        var client = ClientWith(transport);

        var entries = new List<AcsSnapshotEntry<TestTemplate>>();
        await foreach (var entry in client.SubscribeActiveAsync<TestTemplate>(
            Alice, LedgerOffset.Begin, cancellationToken: TestContext.Current.CancellationToken))
        {
            entries.Add(entry);
        }

        entries.Should().ContainSingle().Which.Should().BeOfType<AcsSnapshotEntry<TestTemplate>.Checkpoint>()
            .Which.Resume.Offset.Value.Should().Be(0L);
        transport.Requests.Should().BeEmpty(
            "the page endpoint reads an activeAtOffset of 0 as unset and answers at the ledger end");
    }

    [Fact]
    public async Task CompletionStreamAsync_re_POSTs_the_next_window_from_the_last_observed_offset()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, CompletionWindow("11")),
            (HttpStatusCode.OK, CompletionCheckpointWindow("12")));
        var client = ClientWith(transport);
        using var cancellation = new CancellationTokenSource();

        var observed = await DrainUntilAsync(
            client.CompletionStreamAsync(Alice, LedgerOffset.At(5), cancellation.Token), cancellation, stopAfter: 2);

        observed[0].Should().BeOfType<CompletionStreamEvent.CommandAccepted>();
        observed[1].Should().BeOfType<CompletionStreamEvent.Checkpoint>();
        transport.Requests.Should().HaveCount(2);
        transport.Requests[0].Body.Should().Contain("\"beginExclusive\":\"5\"");
        transport.Requests[1].Body.Should().Contain("\"beginExclusive\":\"11\"");
    }

    [Fact]
    public async Task CompletionStreamAsync_ends_with_a_terminal_StreamError_when_a_later_window_answers_413()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, CompletionCheckpointWindow("11")),
            (HttpStatusCode.RequestEntityTooLarge, """{"message": "too many results"}"""));
        var client = ClientWith(transport);

        var observed = new List<CompletionStreamEvent>();
        await foreach (var completionEvent in client.CompletionStreamAsync(
            Alice, LedgerOffset.At(5), TestContext.Current.CancellationToken))
        {
            observed.Add(completionEvent);
        }

        observed.Should().HaveCount(2);
        observed[0].Should().BeOfType<CompletionStreamEvent.Checkpoint>();
        var error = observed[1].Should().BeOfType<CompletionStreamEvent.StreamError>().Subject;
        error.Status.Should().Be(new TransportStatus.Http(HttpStatusCode.RequestEntityTooLarge));
        error.Message.Should().Contain(nameof(RestLedgerClientOptions.StreamWindowLimit));
    }

    [Fact]
    public async Task CompletionStreamAsync_ends_with_a_terminal_StreamError_when_a_window_carries_no_offset_to_resume_from()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK, """[{"completionResponse": {"Empty": {"value": {}}}}]""");
        var client = ClientWith(transport);

        var observed = new List<CompletionStreamEvent>();
        await foreach (var completionEvent in client.CompletionStreamAsync(
            Alice, LedgerOffset.At(5), TestContext.Current.CancellationToken))
        {
            observed.Add(completionEvent);
        }

        observed.Should().ContainSingle()
            .Which.Should().BeOfType<CompletionStreamEvent.StreamError>()
            .Which.Message.Should().Contain("re-read what was just delivered");
        transport.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task SubscribeAsync_reopens_the_window_when_the_participant_repeats_the_checkpoint_it_opened_from()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, CheckpointWindow("5")),
            (HttpStatusCode.OK, TransactionWindow("6")));
        var client = ClientWith(transport);
        using var cancellation = new CancellationTokenSource();

        var observed = await DrainUntilAsync(
            client.SubscribeAsync<TestTemplate>(Alice, LedgerOffset.At(5), toOffset: null, cancellation.Token),
            cancellation,
            stopAfter: 2);

        observed[0].Should().BeOfType<ContractStreamEvent<TestTemplate>.Checkpoint>();
        observed[1].Should().BeOfType<ContractStreamEvent<TestTemplate>.Created>();
        transport.Requests.Should().HaveCount(2);
        transport.Requests[1].Body.Should().Contain("\"beginExclusive\":\"5\"");
    }

    [Fact]
    public async Task CompletionStreamAsync_reopens_the_window_when_the_participant_repeats_the_checkpoint_it_opened_from()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, CompletionCheckpointWindow("5")),
            (HttpStatusCode.OK, CompletionCheckpointWindow("6")));
        var client = ClientWith(transport);
        using var cancellation = new CancellationTokenSource();

        var observed = await DrainUntilAsync(
            client.CompletionStreamAsync(Alice, LedgerOffset.At(5), cancellation.Token), cancellation, stopAfter: 2);

        observed.Should().AllBeOfType<CompletionStreamEvent.Checkpoint>();
        transport.Requests.Should().HaveCount(2);
        transport.Requests[1].Body.Should().Contain("\"beginExclusive\":\"5\"");
    }

    [Fact]
    public async Task SubscribeAsync_warns_once_a_hundred_consecutive_windows_neither_advance_nor_hold()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, CheckpointWindow("5"));
        using var logs = new CapturingLoggerFactory();
        var timeProvider = new FakeTimeProvider();
        var client = ClientWith(transport, logger: logs.CreateLogger<RestLedgerClient>(), timeProvider: timeProvider);
        using var cancellation = new CancellationTokenSource();

        await DrainUntilAsync(
            client.SubscribeAsync<TestTemplate>(Alice, LedgerOffset.At(5), toOffset: null, cancellation.Token),
            cancellation,
            stopAfter: 100);

        var warning = WarningsFrom(logs).Should().ContainSingle().Subject;
        warning.Should().Contain("100 consecutive windows");
        warning.Should().Contain("offset 5");
        warning.Should().Contain("stream_idle_timeout_ms");
    }

    [Fact]
    public async Task SubscribeAsync_stays_silent_below_a_hundred_consecutive_non_advancing_windows()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, CheckpointWindow("5"));
        using var logs = new CapturingLoggerFactory();
        var timeProvider = new FakeTimeProvider();
        var client = ClientWith(transport, logger: logs.CreateLogger<RestLedgerClient>(), timeProvider: timeProvider);
        using var cancellation = new CancellationTokenSource();

        await DrainUntilAsync(
            client.SubscribeAsync<TestTemplate>(Alice, LedgerOffset.At(5), toOffset: null, cancellation.Token),
            cancellation,
            stopAfter: 99);

        WarningsFrom(logs).Should().BeEmpty();
    }

    [Fact]
    public async Task SubscribeAsync_stays_silent_while_the_participant_holds_each_non_advancing_window()
    {
        var windowIdleTimeout = TimeSpan.FromMilliseconds(10);
        var timeProvider = new FakeTimeProvider();
        var transport = new RecordingHttpHandler()
            .WithResponse(HttpStatusCode.OK, CheckpointWindow("5"))
            .WithResponseDelay(TimeSpan.FromMilliseconds(15), timeProvider);
        using var logs = new CapturingLoggerFactory();
        var client = ClientWith(
            transport,
            windowIdleTimeout: windowIdleTimeout,
            logger: logs.CreateLogger<RestLedgerClient>(),
            timeProvider: timeProvider);
        using var cancellation = new CancellationTokenSource();

        await DrainUntilAsync(
            client.SubscribeAsync<TestTemplate>(Alice, LedgerOffset.At(5), toOffset: null, cancellation.Token),
            cancellation,
            stopAfter: 110);

        WarningsFrom(logs).Should().BeEmpty();
    }

    [Fact]
    public async Task SubscribeAsync_restarts_the_count_when_a_window_advances_the_offset()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            [
                .. Enumerable.Repeat((HttpStatusCode.OK, CheckpointWindow("5")), 99),
                (HttpStatusCode.OK, TransactionWindow("6")),
                (HttpStatusCode.OK, CheckpointWindow("6")),
            ]);
        using var logs = new CapturingLoggerFactory();
        var timeProvider = new FakeTimeProvider();
        var client = ClientWith(transport, logger: logs.CreateLogger<RestLedgerClient>(), timeProvider: timeProvider);
        using var cancellation = new CancellationTokenSource();

        await DrainUntilAsync(
            client.SubscribeAsync<TestTemplate>(Alice, LedgerOffset.At(5), toOffset: null, cancellation.Token),
            cancellation,
            stopAfter: 150);

        WarningsFrom(logs).Should().BeEmpty();
    }

    [Fact]
    public async Task CompletionStreamAsync_repeats_the_warning_at_each_doubling_of_the_non_advancing_run()
    {
        var transport = new RecordingHttpHandler().WithResponse(
            HttpStatusCode.OK, CompletionCheckpointWindow("5"));
        using var logs = new CapturingLoggerFactory();
        var timeProvider = new DelayRecordingTimeProvider();
        var client = ClientWith(transport, logger: logs.CreateLogger<RestLedgerClient>(), timeProvider: timeProvider);
        using var cancellation = new CancellationTokenSource();

        await DrainUntilAsync(client.CompletionStreamAsync(Alice, LedgerOffset.At(5), cancellation.Token), cancellation, stopAfter: 250);

        var warnings = WarningsFrom(logs);
        warnings.Should().HaveCount(2);
        warnings[0].Should().Contain("100 consecutive windows");
        warnings[1].Should().Contain("200 consecutive windows");
    }

    [Fact]
    public async Task SubscribeAsync_waits_the_idle_timeout_before_each_reopen_once_a_hundred_windows_came_back_unpaced()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, CheckpointWindow("5"));
        var timeProvider = new DelayRecordingTimeProvider();
        var client = ClientWith(transport, windowIdleTimeout: TimeSpan.FromSeconds(2), timeProvider: timeProvider);
        using var cancellation = new CancellationTokenSource();

        await DrainUntilAsync(
            client.SubscribeAsync<TestTemplate>(Alice, LedgerOffset.At(5), toOffset: null, cancellation.Token),
            cancellation,
            stopAfter: 105);

        timeProvider.RequestedDelays.Should().Equal(Enumerable.Repeat(TimeSpan.FromSeconds(2), 5));
        transport.Requests.Should().HaveCount(105);
    }

    [Fact]
    public async Task CompletionStreamAsync_waits_the_idle_timeout_before_each_reopen_once_a_hundred_windows_came_back_unpaced()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, CompletionCheckpointWindow("5"));
        var timeProvider = new DelayRecordingTimeProvider();
        var client = ClientWith(transport, windowIdleTimeout: TimeSpan.FromMilliseconds(750), timeProvider: timeProvider);
        using var cancellation = new CancellationTokenSource();

        await DrainUntilAsync(
            client.CompletionStreamAsync(Alice, LedgerOffset.At(5), cancellation.Token), cancellation, stopAfter: 102);

        timeProvider.RequestedDelays.Should().Equal(Enumerable.Repeat(TimeSpan.FromMilliseconds(750), 2));
    }

    [Fact]
    public async Task SubscribeAsync_does_not_wait_below_a_hundred_consecutive_unpaced_windows()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, CheckpointWindow("5"));
        var timeProvider = new DelayRecordingTimeProvider();
        var client = ClientWith(transport, timeProvider: timeProvider);
        using var cancellation = new CancellationTokenSource();

        await DrainUntilAsync(
            client.SubscribeAsync<TestTemplate>(Alice, LedgerOffset.At(5), toOffset: null, cancellation.Token),
            cancellation,
            stopAfter: 99);

        timeProvider.RequestedDelays.Should().BeEmpty();
    }

    [Fact]
    public async Task SubscribeAsync_does_not_wait_between_windows_the_participant_holds()
    {
        var timeProvider = new DelayRecordingTimeProvider();
        var transport = new RecordingHttpHandler()
            .WithResponse(HttpStatusCode.OK, CheckpointWindow("5"))
            .WithResponseDelay(TimeSpan.FromMilliseconds(15), timeProvider);
        var client = ClientWith(transport, windowIdleTimeout: TimeSpan.FromMilliseconds(10), timeProvider: timeProvider);
        using var cancellation = new CancellationTokenSource();

        await DrainUntilAsync(
            client.SubscribeAsync<TestTemplate>(Alice, LedgerOffset.At(5), toOffset: null, cancellation.Token),
            cancellation,
            stopAfter: 110);

        timeProvider.RequestedDelays.Should().BeEmpty();
    }

    [Fact]
    public async Task SubscribeAsync_does_not_wait_when_windows_advance_the_offset_after_a_run_of_unpaced_ones()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            [
                .. Enumerable.Repeat((HttpStatusCode.OK, CheckpointWindow("5")), 99),
                (HttpStatusCode.OK, TransactionWindow("6")),
                (HttpStatusCode.OK, CheckpointWindow("6")),
            ]);
        var timeProvider = new DelayRecordingTimeProvider();
        var client = ClientWith(transport, timeProvider: timeProvider);
        using var cancellation = new CancellationTokenSource();

        await DrainUntilAsync(
            client.SubscribeAsync<TestTemplate>(Alice, LedgerOffset.At(5), toOffset: null, cancellation.Token),
            cancellation,
            stopAfter: 150);

        timeProvider.RequestedDelays.Should().BeEmpty();
    }

    [Fact]
    public async Task SubscribeAsync_ends_promptly_when_the_caller_cancels_during_the_wait_before_a_reopen()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, CheckpointWindow("5"));
        var timeProvider = new DelayRecordingTimeProvider(elapseDelays: false);
        var client = ClientWith(transport, timeProvider: timeProvider);
        using var cancellation = new CancellationTokenSource();
        var drain = Task.Run(async () =>
        {
            await foreach (var _ in client.SubscribeAsync<TestTemplate>(
                Alice, LedgerOffset.At(5), toOffset: null, cancellation.Token))
            {
            }
        }, TestContext.Current.CancellationToken);

        await timeProvider.FirstDelayRequested.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();

        await drain.Invoking(task => task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken))
            .Should().ThrowAsync<OperationCanceledException>();
        transport.Requests.Should().HaveCount(100);
    }

    private const string RejectionNamingAParty =
        """{"code": "INVALID_ARGUMENT", "cause": "party carol::1220 is unknown"}""";

    private async Task<(List<string> Warnings, List<string> Debugs)> WarningsOfARejectedWindow(bool emitPartyAndContractSpanTags)
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.BadRequest, RejectionNamingAParty);
        using var logs = new CapturingLoggerFactory();
        var client = ClientWith(
            transport,
            logger: logs.CreateLogger<RestLedgerClient>(),
            emitPartyAndContractSpanTags: emitPartyAndContractSpanTags);

        await foreach (var _ in client.SubscribeAsync<TestTemplate>(
            Alice, LedgerOffset.At(5), toOffset: null, TestContext.Current.CancellationToken))
        {
        }

        return (WarningsFrom(logs), DebugsFrom(logs));
    }

    private async Task<(List<string> Warnings, List<string> Debugs)> WarningsOfAnUnansweredWindow(bool emitPartyAndContractSpanTags)
    {
        var transport = new RecordingHttpHandler().WithTransportException(new HttpRequestException("connection to carol::1220 refused"));
        using var logs = new CapturingLoggerFactory();
        var client = ClientWith(
            transport,
            logger: logs.CreateLogger<RestLedgerClient>(),
            emitPartyAndContractSpanTags: emitPartyAndContractSpanTags);

        await foreach (var _ in client.SubscribeAsync<TestTemplate>(
            Alice, LedgerOffset.At(5), toOffset: null, TestContext.Current.CancellationToken))
        {
        }

        return (WarningsFrom(logs), DebugsFrom(logs));
    }

    [Fact]
    public async Task SubscribeAsync_logs_a_rejected_window_with_its_status_but_not_the_server_message_by_default()
    {
        var (warnings, debugs) = await WarningsOfARejectedWindow(emitPartyAndContractSpanTags: false);

        warnings.Should().Equal(
            "Stream window request failed with status Http { StatusCode = BadRequest } — surfaced in-band as a terminal StreamError");
        debugs.Should().NotContain(message => message.Contains("carol::1220", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SubscribeAsync_logs_the_server_message_of_a_rejected_window_only_at_Debug_when_opted_in()
    {
        var (warnings, debugs) = await WarningsOfARejectedWindow(emitPartyAndContractSpanTags: true);

        warnings.Should().Equal(
            "Stream window request failed with status Http { StatusCode = BadRequest } — surfaced in-band as a terminal StreamError");
        debugs.Should().Contain(
            "Stream window failure detail for status Http { StatusCode = BadRequest }: party carol::1220 is unknown");
    }

    [Fact]
    public async Task SubscribeAsync_logs_an_unanswered_window_with_its_status_but_not_the_transport_message_by_default()
    {
        var (warnings, _) = await WarningsOfAnUnansweredWindow(emitPartyAndContractSpanTags: false);

        warnings.Should().Equal(
            "Stream window request failed with status NoResponse { } — surfaced in-band as a terminal StreamError");
    }

    [Fact]
    public async Task SubscribeAsync_logs_the_transport_message_of_an_unanswered_window_only_at_Debug_when_opted_in()
    {
        var (warnings, debugs) = await WarningsOfAnUnansweredWindow(emitPartyAndContractSpanTags: true);

        warnings.Should().Equal(
            "Stream window request failed with status NoResponse { } — surfaced in-band as a terminal StreamError");
        debugs.Should().Contain(
            "Stream window failure detail for status NoResponse { }: connection to carol::1220 refused");
    }

    private const string RegressedWindowMessage = "behind an offset it already delivered";

    private const string NoProgressWindowMessage = "at or before the offset it was opened from";

    private async Task<(List<ContractStreamEvent<TestTemplate>> Events, RecordingHttpHandler Transport)> DrainUpdatesAsync(
        long? toOffset, params string[] windows)
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            [.. windows.Select(window => (HttpStatusCode.OK, window))]);
        var client = ClientWith(transport);
        var observed = new List<ContractStreamEvent<TestTemplate>>();
        await foreach (var streamEvent in client.SubscribeAsync<TestTemplate>(
            Alice,
            LedgerOffset.At(5),
            toOffset is { } end ? LedgerOffset.At(end) : null,
            TestContext.Current.CancellationToken))
        {
            observed.Add(streamEvent);
        }

        return (observed, transport);
    }

    [Fact]
    public async Task SubscribeAsync_ends_with_a_StreamError_when_a_window_steps_back_to_an_earlier_offset()
    {
        var (observed, transport) = await DrainUpdatesAsync(null, TransactionWindow("7", "6"));

        observed.Should().HaveCount(2);
        observed[0].Should().BeOfType<ContractStreamEvent<TestTemplate>.Created>();
        observed[1].Should().BeOfType<ContractStreamEvent<TestTemplate>.StreamError>()
            .Which.Message.Should().Contain(RegressedWindowMessage);
        transport.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task SubscribeAsync_ends_with_a_StreamError_when_a_checkpoint_steps_back_behind_a_delivered_transaction()
    {
        var window = "[" + TransactionEntry.Replace(OffsetPlaceholder, "7", StringComparison.Ordinal) + "," +
            CheckpointEntry.Replace(OffsetPlaceholder, "6", StringComparison.Ordinal) + "]";

        var (observed, transport) = await DrainUpdatesAsync(null, window);

        observed.Should().HaveCount(2);
        observed[1].Should().BeOfType<ContractStreamEvent<TestTemplate>.StreamError>()
            .Which.Message.Should().Contain(RegressedWindowMessage);
        transport.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task SubscribeAsync_stops_at_the_first_regressed_entry_and_delivers_nothing_after_it()
    {
        var (observed, transport) = await DrainUpdatesAsync(
            null, TransactionWindow("7", "6", "9"), TransactionWindow("10"));

        observed.OfType<ContractStreamEvent<TestTemplate>.Created>().Should().ContainSingle();
        observed[^1].Should().BeOfType<ContractStreamEvent<TestTemplate>.StreamError>();
        transport.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task SubscribeAsync_ends_with_a_StreamError_when_the_next_window_answers_at_or_before_its_opening_offset()
    {
        var (observed, transport) = await DrainUpdatesAsync(
            null, TransactionWindow("11"), TransactionWindow("8"));

        observed.Should().HaveCount(2);
        observed[0].Should().BeOfType<ContractStreamEvent<TestTemplate>.Created>();
        observed[1].Should().BeOfType<ContractStreamEvent<TestTemplate>.StreamError>()
            .Which.Message.Should().Contain(NoProgressWindowMessage);
        transport.Requests.Should().HaveCount(2);
        transport.Requests[1].Body.Should().Contain("\"beginExclusive\":\"11\"");
    }

    [Fact]
    public async Task SubscribeAsync_ends_with_a_StreamError_instead_of_replaying_a_transaction_at_the_opening_offset()
    {
        var (observed, transport) = await DrainUpdatesAsync(null, TransactionWindow("5"));

        observed.Should().ContainSingle()
            .Which.Should().BeOfType<ContractStreamEvent<TestTemplate>.StreamError>()
            .Which.Message.Should().Contain(NoProgressWindowMessage);
        transport.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task SubscribeAsync_ends_a_bounded_range_with_a_StreamError_when_a_window_steps_back()
    {
        var (observed, transport) = await DrainUpdatesAsync(20, TransactionWindow("8", "7"));

        observed[^1].Should().BeOfType<ContractStreamEvent<TestTemplate>.StreamError>()
            .Which.Message.Should().Contain(RegressedWindowMessage);
        transport.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task SubscribeAsync_accepts_several_entries_at_one_offset_inside_a_progressing_window()
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, TransactionWindow("6", "6")),
            (HttpStatusCode.OK, CheckpointWindow("6")),
            (HttpStatusCode.OK, TransactionWindow("7")));
        var client = ClientWith(transport);
        using var cancellation = new CancellationTokenSource();

        var observed = await DrainUntilAsync(
            client.SubscribeAsync<TestTemplate>(Alice, LedgerOffset.At(5), toOffset: null, cancellation.Token),
            cancellation,
            stopAfter: 4);

        observed.OfType<ContractStreamEvent<TestTemplate>.StreamError>().Should().BeEmpty();
        transport.Requests.Should().HaveCount(3);
        transport.Requests[1].Body.Should().Contain("\"beginExclusive\":\"6\"");
        transport.Requests[2].Body.Should().Contain("\"beginExclusive\":\"6\"");
    }

    [Fact]
    public async Task SubscribeAsync_ends_with_a_StreamError_for_the_interface_typed_overload_when_a_window_steps_back()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, TransactionWindow("7", "6"));
        var client = ClientWith(transport);

        var observed = new List<InterfaceStreamEvent<IViewedInterfaceMarker, ViewedInterfaceView>>();
        await foreach (var streamEvent in client.SubscribeAsync<IViewedInterfaceMarker, ViewedInterfaceView>(
            new ViewDescriptor<IViewedInterfaceMarker, ViewedInterfaceView>(),
            Alice,
            LedgerOffset.At(5),
            toOffset: null,
            TestContext.Current.CancellationToken))
        {
            observed.Add(streamEvent);
        }

        observed[^1].Should().BeOfType<InterfaceStreamEvent<IViewedInterfaceMarker, ViewedInterfaceView>.StreamError>()
            .Which.Message.Should().Contain(RegressedWindowMessage);
        transport.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task CompletionStreamAsync_ends_with_a_StreamError_when_a_window_steps_back_to_an_earlier_offset()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, CompletionWindow("7", "6"));
        var client = ClientWith(transport);

        var observed = new List<CompletionStreamEvent>();
        await foreach (var completionEvent in client.CompletionStreamAsync(
            Alice, LedgerOffset.At(5), TestContext.Current.CancellationToken))
        {
            observed.Add(completionEvent);
        }

        observed.Should().HaveCount(2);
        observed[0].Should().BeOfType<CompletionStreamEvent.CommandAccepted>();
        observed[1].Should().BeOfType<CompletionStreamEvent.StreamError>()
            .Which.Message.Should().Contain(RegressedWindowMessage);
        transport.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task CompletionStreamAsync_ends_with_a_StreamError_instead_of_replaying_a_completion_at_the_opening_offset()
    {
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, CompletionWindow("5"));
        var client = ClientWith(transport);

        var observed = new List<CompletionStreamEvent>();
        await foreach (var completionEvent in client.CompletionStreamAsync(
            Alice, LedgerOffset.At(5), TestContext.Current.CancellationToken))
        {
            observed.Add(completionEvent);
        }

        observed.Should().ContainSingle()
            .Which.Should().BeOfType<CompletionStreamEvent.StreamError>()
            .Which.Message.Should().Contain(NoProgressWindowMessage);
        transport.Requests.Should().ContainSingle();
    }

    [Fact]
    public async Task CompletionStreamAsync_ends_with_a_StreamError_when_a_checkpoint_steps_back_behind_a_completion()
    {
        var window = "[" + CompletionEntry.Replace(OffsetPlaceholder, "7", StringComparison.Ordinal) + "," +
            CompletionCheckpointEntry.Replace(OffsetPlaceholder, "6", StringComparison.Ordinal) + "]";
        var transport = new RecordingHttpHandler().WithResponse(HttpStatusCode.OK, window);
        var client = ClientWith(transport);

        var observed = new List<CompletionStreamEvent>();
        await foreach (var completionEvent in client.CompletionStreamAsync(
            Alice, LedgerOffset.At(5), TestContext.Current.CancellationToken))
        {
            observed.Add(completionEvent);
        }

        observed[^1].Should().BeOfType<CompletionStreamEvent.StreamError>()
            .Which.Message.Should().Contain(RegressedWindowMessage);
        transport.Requests.Should().ContainSingle();
    }

    private static List<string> DebugsFrom(CapturingLoggerFactory logs) =>
        [.. logs.Records.Where(record => record.Level == LogLevel.Debug).Select(record => record.Message)];

    private static List<string> WarningsFrom(CapturingLoggerFactory logs) =>
        [.. logs.Records.Where(record => record.Level == LogLevel.Warning).Select(record => record.Message)];

    private static async Task<List<TEvent>> DrainUntilAsync<TEvent>(
        IAsyncEnumerable<TEvent> stream, CancellationTokenSource cancellation, int stopAfter)
    {
        var observed = new List<TEvent>();
        var drain = async () =>
        {
            await foreach (var streamEvent in stream)
            {
                observed.Add(streamEvent);
                if (observed.Count == stopAfter)
                {
                    await cancellation.CancelAsync();
                }
            }
        };

        await drain.Should().ThrowAsync<OperationCanceledException>();
        return observed;
    }

    private async Task<Exception?> ExceptionLoggedByAnUndecodableSnapshotPage(bool emitPartyAndContractSpanTags)
    {
        var transport = new RecordingHttpHandler().WithResponseSequence(
            (HttpStatusCode.OK, ActiveContractsPage("page-2", "00a")),
            (HttpStatusCode.OK, "[]"));
        using var logs = new CapturingLoggerFactory();
        var client = ClientWith(
            transport,
            windowLimit: 1,
            logger: logs.CreateLogger<RestLedgerClient>(),
            emitPartyAndContractSpanTags: emitPartyAndContractSpanTags);

        await foreach (var _ in client.SubscribeActiveAsync<TestTemplate>(
            Alice, LedgerOffset.At(9), cancellationToken: TestContext.Current.CancellationToken))
        {
        }

        return logs.Records
            .Single(record => record.Message.StartsWith("Stream window response body from", StringComparison.Ordinal))
            .Exception;
    }

    [Fact]
    public async Task SubscribeActiveAsync_logs_only_the_exception_type_of_an_undecodable_page_by_default()
    {
        var exception = await ExceptionLoggedByAnUndecodableSnapshotPage(emitPartyAndContractSpanTags: false);

        exception!.Message.Should().Be("System.Text.Json.JsonException");
    }

    [Fact]
    public async Task SubscribeActiveAsync_logs_the_exception_of_an_undecodable_page_when_party_and_contract_tags_are_opted_in()
    {
        var exception = await ExceptionLoggedByAnUndecodableSnapshotPage(emitPartyAndContractSpanTags: true);

        exception.Should().BeOfType<JsonException>();
    }
}
