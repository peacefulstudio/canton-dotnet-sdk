// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Daml.Ledger.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Canton.Ledger.Grpc.Client.Tests;

public sealed class GrpcRedirectTests
{
    public GrpcRedirectTests() =>
        AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);

    [Fact]
    public void BuildOptions_default_handler_does_not_follow_redirects()
    {
        var options = new LedgerClientOptions { GrpcAddress = "https://localhost:5001" };

        var handler = LedgerGrpcChannel.BuildOptions(options).HttpHandler
            .Should().BeOfType<SocketsHttpHandler>().Subject;

        handler.AllowAutoRedirect.Should().BeFalse();
    }

    [Fact]
    public void BuildOptions_lets_a_ConfigureChannel_hook_turn_redirects_back_on()
    {
        var options = new LedgerClientOptions
        {
            GrpcAddress = "https://localhost:5001",
            ConfigureChannel = channel => ((SocketsHttpHandler)channel.HttpHandler!).AllowAutoRedirect = true,
        };

        var handler = LedgerGrpcChannel.BuildOptions(options).HttpHandler
            .Should().BeOfType<SocketsHttpHandler>().Subject;

        handler.AllowAutoRedirect.Should().BeTrue();
    }

    [Theory]
    [InlineData(307)]
    [InlineData(308)]
    public async Task GetLedgerEndAsync_reports_a_redirect_as_a_failure_without_sending_the_call_to_its_target(
        int redirectStatusCode)
    {
        await using var servers = await RedirectingH2cServers.StartAsync(redirectStatusCode);
        await using var provider = BuildProvider(servers.RedirectorAddress);
        var reader = provider.GetRequiredService<ILedgerReader>();

        var act = () => reader.GetLedgerEndAsync(cancellationToken: TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<LedgerOperationException>();
        servers.TargetRequestPaths.Should().BeEmpty();
    }

    [Theory]
    [InlineData(307)]
    [InlineData(308)]
    public async Task AllocatePartyAsync_reports_a_redirect_as_a_failure_without_sending_the_mutation_to_its_target(
        int redirectStatusCode)
    {
        await using var servers = await RedirectingH2cServers.StartAsync(redirectStatusCode);
        await using var provider = BuildProvider(servers.RedirectorAddress);
        var admin = provider.GetRequiredService<IAdminClient>();

        var act = () => admin.AllocatePartyAsync("alice", cancellationToken: TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<LedgerOperationException>();
        servers.TargetRequestPaths.Should().BeEmpty();
    }

    private static ServiceProvider BuildProvider(string grpcAddress)
    {
        var services = new ServiceCollection();
        services.AddLedgerClient(options => options.GrpcAddress = grpcAddress);
        services.AddAdminClient(options => options.GrpcAddress = grpcAddress);
        return services.BuildServiceProvider();
    }
}
