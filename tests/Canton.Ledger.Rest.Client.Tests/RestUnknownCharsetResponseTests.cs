// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Text;
using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Testing.Helpers;
using Daml.Ledger.Abstractions;
using Daml.Runtime;
using Daml.Runtime.Outcomes;
using Microsoft.Extensions.Options;
using Xunit;

namespace Canton.Ledger.Rest.Client.Tests;

public sealed class RestUnknownCharsetResponseTests : IDisposable
{
    private readonly List<StubHttpClientFactory> _factories = [];

    public void Dispose()
    {
        foreach (var factory in _factories)
        {
            factory.Dispose();
        }
    }

    public static TheoryData<string, string> CharsetsTheRuntimeReads() =>
        new()
        {
            { "utf-8", "utf-8" },
            { "UTF-8", "utf-8" },
            { "\"utf-8\"", "utf-8" },
            { "\"UTF-8\"", "utf-8" },
            { "utf-16", "utf-16" },
            { "\"utf-16\"", "utf-16" },
            { "", "utf-8" },
            { "\"", "utf-8" },
            { "\"\"utf-8\"\"", "utf-8" },
        };

    public static TheoryData<string> CharsetsTheRuntimeRefuses() =>
        ["bogus-charset", "\"bogus-charset\"", "\"\"", "'utf-8'", "\" utf-8\""];

    [Theory]
    [MemberData(nameof(CharsetsTheRuntimeReads))]
    public async Task A_read_is_decoded_when_the_response_declares_a_character_set_the_runtime_reads(
        string declaredCharset, string encodingOfTheBody)
    {
        var ledger = LedgerServing(
            HttpStatusCode.OK,
            Encoding.GetEncoding(encodingOfTheBody).GetBytes("""{"offset": "5"}"""),
            $"application/json; charset={declaredCharset}");

        var end = await ledger.GetLedgerEndAsync(cancellationToken: TestContext.Current.CancellationToken);

        end.Should().Be(LedgerOffset.At(5));
    }

    [Theory]
    [MemberData(nameof(CharsetsTheRuntimeRefuses))]
    public async Task A_read_whose_response_declares_a_character_set_the_runtime_refuses_is_reported_as_UndecodableBody_and_not_committed(
        string declaredCharset)
    {
        var ledger = LedgerServing(
            HttpStatusCode.OK, Encoding.UTF8.GetBytes("""{"offset": "5"}"""), $"application/json; charset={declaredCharset}");

        var thrown = (await ledger.Invoking(client => client.GetLedgerEndAsync(cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<LedgerOperationException>()).Which;

        thrown.Status.Should().Be(new TransportStatus.UndecodableBody());
        thrown.CommitState.Should().Be(CommitState.NotCommitted);
        thrown.InnerException.Should().BeOfType<MalformedResponseException>()
            .Which.Detail.Should().Be($"The response declares the character set '{declaredCharset}', which this runtime does not know.");
    }

    [Fact]
    public async Task A_read_whose_response_declares_an_unknown_character_set_carries_the_runtime_refusal_as_its_inner_chain()
    {
        var ledger = LedgerServing(
            HttpStatusCode.OK, Encoding.UTF8.GetBytes("""{"offset": "5"}"""), "application/json; charset=bogus-charset");

        var thrown = (await ledger.Invoking(client => client.GetLedgerEndAsync(cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<LedgerOperationException>()).Which;

        var malformed = thrown.InnerException.Should().BeOfType<MalformedResponseException>().Subject;
        var runtimeRefusal = malformed.InnerException.Should().BeOfType<InvalidOperationException>().Subject;
        runtimeRefusal.InnerException.Should().BeOfType<ArgumentException>();
    }

    [Theory]
    [MemberData(nameof(CharsetsTheRuntimeRefuses))]
    public async Task A_write_that_took_effect_whose_response_declares_a_character_set_the_runtime_refuses_is_reported_as_UndecodableBody_and_committed(
        string declaredCharset)
    {
        var ledger = LedgerServing(
            HttpStatusCode.OK,
            Encoding.UTF8.GetBytes("""{"updateId": "u-1", "completionOffset": "5"}"""),
            $"application/json; charset={declaredCharset}");

        var thrown = (await ledger.Invoking(client => client.SubmitAndWaitAsync(
                EntryPointInvocations.Submission(), cancellationToken: TestContext.Current.CancellationToken))
            .Should().ThrowAsync<LedgerOperationException>()).Which;

        thrown.Status.Should().Be(new TransportStatus.UndecodableBody());
        thrown.CommitState.Should().Be(CommitState.Committed);
        thrown.InnerException.Should().BeOfType<MalformedResponseException>();
    }

    private RestLedgerClient LedgerServing(HttpStatusCode status, byte[] body, string contentType)
    {
        var factory = new StubHttpClientFactory(new RecordingHttpHandler().WithBinaryResponse(status, body, contentType));
        _factories.Add(factory);
        return new RestLedgerClient(
            factory, Options.Create(new RestLedgerClientOptions { HttpAddress = "http://localhost:7575" }));
    }
}
