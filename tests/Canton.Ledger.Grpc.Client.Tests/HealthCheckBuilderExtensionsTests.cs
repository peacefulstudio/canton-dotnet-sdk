// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Com.Daml.Ledger.Api.V2;
using Daml.Ledger.Abstractions;
using Daml.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Canton.Ledger.Grpc.Client.Tests;

public class HealthCheckBuilderExtensionsTests
{
    [Fact]
    public void AddLedgerClient_registers_health_check_with_default_name()
    {
        var services = new ServiceCollection();
        services.AddHealthChecks().AddLedgerClient();

        var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<HealthCheckServiceOptions>>();

        options.Value.Registrations.Should().ContainSingle(r => r.Name == "canton-ledger");
    }

    [Fact]
    public void AddLedgerClient_registers_health_check_with_custom_name_and_tags()
    {
        var services = new ServiceCollection();
        services.AddHealthChecks().AddLedgerClient(
            name: "ledger-custom",
            tags: ["grpc", "ready"]);

        var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<HealthCheckServiceOptions>>();

        var registration = options.Value.Registrations.Should().ContainSingle(r => r.Name == "ledger-custom").Subject;
        registration.Tags.Should().Contain(["grpc", "ready"]);
    }

    [Fact]
    public async Task AddLedgerClient_health_check_logs_the_failed_probe_to_the_registered_ILoggerFactory()
    {
        var loggerFactory = new CapturingLoggerFactory();
        var unreachable = new CannedResponseCallInvoker(_ => throw new InvalidOperationException("Connection refused"));

        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(loggerFactory);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        services.AddSingleton(GrpcClientHarness.CreateClients(unreachable).Ledger);
        services.AddHealthChecks().AddLedgerClient();

        var provider = services.BuildServiceProvider();
        var registration = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>()
            .Value.Registrations.Single();
        var healthCheck = registration.Factory(provider);

        await healthCheck.CheckHealthAsync(
            new HealthCheckContext { Registration = registration },
            TestContext.Current.CancellationToken);

        loggerFactory.Records.Should().Contain(r =>
            r.Category == typeof(LedgerHealthCheck).FullName
            && r.Level == LogLevel.Warning
            && r.Message.Contains("Ledger health check failed"));
    }

    [Fact]
    public async Task AddLedgerClient_health_check_probes_the_gRPC_adapter_when_another_transport_won_ILedgerClient()
    {
        var otherTransport = Substitute.For<ILedgerClient>();
        otherTransport.GetLedgerEndAsync(Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>())
            .Returns(LedgerOffset.At(42));
        var grpcStub = CannedResponseCallInvoker.Answering(new GetLedgerEndResponse { Offset = 7L });

        var services = new ServiceCollection();
        services.AddSingleton(otherTransport);
        services.AddSingleton(GrpcClientHarness.CreateClients(grpcStub).Ledger);
        services.AddHealthChecks().AddLedgerClient();

        var provider = services.BuildServiceProvider();
        var registration = provider.GetRequiredService<IOptions<HealthCheckServiceOptions>>()
            .Value.Registrations.Single();
        var healthCheck = registration.Factory(provider);

        var result = await healthCheck.CheckHealthAsync(
            new HealthCheckContext { Registration = registration },
            TestContext.Current.CancellationToken);

        result.Data.Should().ContainKey("ledgerEnd").WhoseValue.Should().Be(7L);
        grpcStub.RecordedCalls.Should().Equal("/com.daml.ledger.api.v2.StateService/GetLedgerEnd");
        await otherTransport.DidNotReceive().GetLedgerEndAsync(Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void AddLedgerClient_throws_for_null_builder()
    {
        IHealthChecksBuilder builder = null!;

        var act = () => builder.AddLedgerClient();

        act.Should().Throw<ArgumentNullException>().WithParameterName("builder");
    }
}
