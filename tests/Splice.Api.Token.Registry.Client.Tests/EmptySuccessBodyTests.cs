// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using AllocationInstructionV1 = Splice.Api.Token.Registry.Client.AllocationInstructionV1;
using AllocationInstructionV2 = Splice.Api.Token.Registry.Client.AllocationInstructionV2;
using AllocationV1 = Splice.Api.Token.Registry.Client.AllocationV1;
using AllocationV2 = Splice.Api.Token.Registry.Client.AllocationV2;
using TokenMetadataV1 = Splice.Api.Token.Registry.Client.TokenMetadataV1;
using TransferInstructionV1 = Splice.Api.Token.Registry.Client.TransferInstructionV1;
using TransferInstructionV2 = Splice.Api.Token.Registry.Client.TransferInstructionV2;

namespace Splice.Api.Token.Registry.Client.Tests;

public class EmptySuccessBodyTests
{
    private static readonly Dictionary<string, Func<IServiceProvider, CancellationToken, Task>> Calls = new()
    {
        ["AllocationInstructionV1.GetAllocationFactory"] = (sp, ct) =>
            sp.GetRequiredService<AllocationInstructionV1.IAllocationInstructionV1Api>().GetAllocationFactory(new AllocationInstructionV1.GetFactoryRequest(), ct),
        ["AllocationInstructionV2.GetAllocationFactory"] = (sp, ct) =>
            sp.GetRequiredService<AllocationInstructionV2.IAllocationInstructionV2Api>().GetAllocationFactory(new AllocationInstructionV2.GetFactoryRequest(), ct),
        ["AllocationInstructionV2.GetAllocationInstructionAcceptContext"] = (sp, ct) =>
            sp.GetRequiredService<AllocationInstructionV2.IAllocationInstructionV2Api>().GetAllocationInstructionAcceptContext("ai-1", new AllocationInstructionV2.GetChoiceContextRequest(), ct),
        ["AllocationInstructionV2.GetAllocationInstructionWithdrawContext"] = (sp, ct) =>
            sp.GetRequiredService<AllocationInstructionV2.IAllocationInstructionV2Api>().GetAllocationInstructionWithdrawContext("ai-1", new AllocationInstructionV2.GetChoiceContextRequest(), ct),
        ["AllocationV1.GetAllocationTransferContext"] = (sp, ct) =>
            sp.GetRequiredService<AllocationV1.IAllocationV1Api>().GetAllocationTransferContext("a-1", new AllocationV1.GetChoiceContextRequest(), ct),
        ["AllocationV1.GetAllocationWithdrawContext"] = (sp, ct) =>
            sp.GetRequiredService<AllocationV1.IAllocationV1Api>().GetAllocationWithdrawContext("a-1", new AllocationV1.GetChoiceContextRequest(), ct),
        ["AllocationV1.GetAllocationCancelContext"] = (sp, ct) =>
            sp.GetRequiredService<AllocationV1.IAllocationV1Api>().GetAllocationCancelContext("a-1", new AllocationV1.GetChoiceContextRequest(), ct),
        ["AllocationV2.GetSettlementFactory"] = (sp, ct) =>
            sp.GetRequiredService<AllocationV2.IAllocationV2Api>().GetSettlementFactory(new AllocationV2.GetFactoryRequest(), ct),
        ["AllocationV2.GetAllocationWithdrawContext"] = (sp, ct) =>
            sp.GetRequiredService<AllocationV2.IAllocationV2Api>().GetAllocationWithdrawContext("a-1", new AllocationV2.GetChoiceContextRequest(), ct),
        ["AllocationV2.GetAllocationCancelContext"] = (sp, ct) =>
            sp.GetRequiredService<AllocationV2.IAllocationV2Api>().GetAllocationCancelContext("a-1", new AllocationV2.GetChoiceContextRequest(), ct),
        ["TokenMetadataV1.GetRegistryInfo"] = (sp, ct) =>
            sp.GetRequiredService<TokenMetadataV1.ITokenMetadataV1Api>().GetRegistryInfo(ct),
        ["TokenMetadataV1.ListInstruments"] = (sp, ct) =>
            sp.GetRequiredService<TokenMetadataV1.ITokenMetadataV1Api>().ListInstruments(cancellationToken: ct),
        ["TokenMetadataV1.GetInstrument"] = (sp, ct) =>
            sp.GetRequiredService<TokenMetadataV1.ITokenMetadataV1Api>().GetInstrument("Amulet", ct),
        ["TransferInstructionV1.GetTransferFactory"] = (sp, ct) =>
            sp.GetRequiredService<TransferInstructionV1.ITransferInstructionV1Api>().GetTransferFactory(new TransferInstructionV1.GetFactoryRequest(), ct),
        ["TransferInstructionV1.GetTransferInstructionAcceptContext"] = (sp, ct) =>
            sp.GetRequiredService<TransferInstructionV1.ITransferInstructionV1Api>().GetTransferInstructionAcceptContext("ti-1", new TransferInstructionV1.GetChoiceContextRequest(), ct),
        ["TransferInstructionV1.GetTransferInstructionRejectContext"] = (sp, ct) =>
            sp.GetRequiredService<TransferInstructionV1.ITransferInstructionV1Api>().GetTransferInstructionRejectContext("ti-1", new TransferInstructionV1.GetChoiceContextRequest(), ct),
        ["TransferInstructionV1.GetTransferInstructionWithdrawContext"] = (sp, ct) =>
            sp.GetRequiredService<TransferInstructionV1.ITransferInstructionV1Api>().GetTransferInstructionWithdrawContext("ti-1", new TransferInstructionV1.GetChoiceContextRequest(), ct),
        ["TransferInstructionV2.GetTransferFactory"] = (sp, ct) =>
            sp.GetRequiredService<TransferInstructionV2.ITransferInstructionV2Api>().GetTransferFactory(new TransferInstructionV2.GetFactoryRequest(), ct),
        ["TransferInstructionV2.GetTransferInstructionAcceptContext"] = (sp, ct) =>
            sp.GetRequiredService<TransferInstructionV2.ITransferInstructionV2Api>().GetTransferInstructionAcceptContext("ti-1", new TransferInstructionV2.GetChoiceContextRequest(), ct),
        ["TransferInstructionV2.GetTransferInstructionRejectContext"] = (sp, ct) =>
            sp.GetRequiredService<TransferInstructionV2.ITransferInstructionV2Api>().GetTransferInstructionRejectContext("ti-1", new TransferInstructionV2.GetChoiceContextRequest(), ct),
        ["TransferInstructionV2.GetTransferInstructionWithdrawContext"] = (sp, ct) =>
            sp.GetRequiredService<TransferInstructionV2.ITransferInstructionV2Api>().GetTransferInstructionWithdrawContext("ti-1", new TransferInstructionV2.GetChoiceContextRequest(), ct),
    };

    public static TheoryData<string, string> EveryMethodWithAnEmptyOrNullBody()
    {
        var data = new TheoryData<string, string>();
        foreach (var method in Calls.Keys)
        {
            data.Add(method, "");
            data.Add(method, "null");
            data.Add(method, " null\n");
        }
        return data;
    }

    [Fact]
    public void The_theory_covers_every_registry_method()
    {
        Calls.Should().HaveCount(21);
    }

    [Theory]
    [MemberData(nameof(EveryMethodWithAnEmptyOrNullBody))]
    public async Task A_success_status_without_a_json_value_fails_with_an_api_exception(string method, string body)
    {
        var provider = Provider(body);

        var failure = await provider.Invoking(sp => Calls[method](sp, TestContext.Current.CancellationToken))
            .Should().ThrowAsync<Refit.ApiException>();

        failure.Which.StatusCode.Should().Be(HttpStatusCode.OK);
        failure.Which.InnerException!.Message.Should().Contain("no JSON value");
    }

    [Fact]
    public async Task An_interface_built_from_the_settings_without_the_registration_still_decodes_a_json_value()
    {
        var api = ManuallyBuilt("""  {"adminId":"DSO::1220","supportedApis":{"splice-api-token-metadata-v1":1}}""");

        var info = await api.GetRegistryInfo(TestContext.Current.CancellationToken);

        info.AdminId.Should().Be("DSO::1220");
    }

    [Fact]
    public async Task An_interface_built_from_the_settings_without_the_registration_stops_reading_a_stalled_body_when_the_caller_cancels()
    {
        var api = Refit.RestService.ForGenerated<TokenMetadataV1.ITokenMetadataV1Api>(
            new HttpClient(new StallingBodyHandler()) { BaseAddress = new Uri("https://registry.example/") },
            SpliceRegistryRefitSettings.Create());
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        caller.CancelAfter(TimeSpan.FromMilliseconds(300));

        var call = api.GetRegistryInfo(caller.Token).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        await call.Invoking(c => c).Should().ThrowAsync<OperationCanceledException>();
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "")]
    [InlineData(HttpStatusCode.InternalServerError, "null")]
    public async Task A_failure_status_still_surfaces_as_an_api_exception_carrying_that_status(HttpStatusCode status, string body)
    {
        var services = new ServiceCollection();
        services.AddSpliceTokenRegistryClients(new Uri("https://registry.example/"))
            .ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(status, body));
        var api = services.BuildServiceProvider().GetRequiredService<TokenMetadataV1.ITokenMetadataV1Api>();

        var failure = await api.Invoking(a => a.GetRegistryInfo(TestContext.Current.CancellationToken))
            .Should().ThrowAsync<Refit.ApiException>();

        failure.Which.StatusCode.Should().Be(status);
        failure.Which.InnerException.Should().BeNull();
    }

    private static TokenMetadataV1.ITokenMetadataV1Api ManuallyBuilt(string body) =>
        Refit.RestService.ForGenerated<TokenMetadataV1.ITokenMetadataV1Api>(
            new HttpClient(new RecordingHandler(HttpStatusCode.OK, body)) { BaseAddress = new Uri("https://registry.example/") },
            SpliceRegistryRefitSettings.Create());

    private static ServiceProvider Provider(string body)
    {
        var services = new ServiceCollection();
        services.AddSpliceTokenRegistryClients(new Uri("https://registry.example/"))
            .ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(HttpStatusCode.OK, body));
        return services.BuildServiceProvider();
    }
}
