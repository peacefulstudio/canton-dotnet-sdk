// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics.CodeAnalysis;
using System.Net.Security;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Authentication;
using Canton.Ledger.Kernel.Authentication.TokenGeneration;
using Canton.Ledger.Kernel.DependencyInjection;
using Canton.Ledger.Kernel.Security;
using Canton.Ledger.Rest.Client.Raw;
using Daml.Ledger.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Refit;

namespace Canton.Ledger.Rest.Client;

/// <summary>
/// Extension methods for registering the Canton JSON Ledger API client with the dependency
/// injection container. <see cref="AddRestLedgerClient(IServiceCollection, IConfiguration)"/>
/// registers the supported JSON Ledger API adapter behind the full Canton participant
/// surface <see cref="Canton.Ledger.Abstractions.ICantonLedgerClient"/> and the four narrower service
/// types it serves — <see cref="ILedgerClient"/>, <see cref="ILedgerReader"/>,
/// <see cref="ILedgerWriter"/> and <see cref="ILedgerStreamer"/> — every one of them
/// <see cref="ServiceLifetime.Transient"/>, so each injection point receives its own adapter over the
/// shared <see cref="HttpClient"/> rather than a shared instance, plus a singleton
/// <see cref="IAdminClient"/>; <see cref="AddRestLedgerRawApis(IServiceCollection, IConfiguration)"/>
/// opts into the low-level Refitter-generated per-service interfaces from
/// <c>Canton.Ledger.Rest.Client.Raw</c>. Both build over one named <see cref="HttpClient"/> carrying
/// the bearer-auth and activity handlers.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// The name of the <see cref="HttpClient"/> the client is built over. Hosts can customize it
    /// further via <c>services.AddHttpClient(HttpClientName)</c>, up to and including supplying a
    /// primary handler of their own — which discards everything
    /// <see cref="RestLedgerClientOptions.Tls"/> configured, so see the remarks before doing so.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Anything a host sets on the named client wins over
    /// <see cref="RestLedgerClientOptions.Tls"/>, whichever of the two registrations comes first
    /// in <c>Program.cs</c>: the typed TLS material is applied ahead of every host action, so a
    /// host action that assigns a primary handler of its own replaces it, silently and by design.
    /// Configuring an unrelated concern through <c>UseSocketsHttpHandler</c> — a proxy, a
    /// connection limit — keeps the typed TLS material, because that overload merges into the
    /// handler already in place; only
    /// <c>ConfigurePrimaryHttpMessageHandler(Func&lt;HttpMessageHandler&gt;)</c> replaces it
    /// wholesale, which is the overload that means "I am taking over the handler".
    /// </para>
    /// <para>
    /// The mechanism is the head of one list: the typed material is applied by an action inserted
    /// at position 0 of <c>HttpClientFactoryOptions.HttpMessageHandlerBuilderActions</c>, while
    /// every <c>AddHttpClient</c> extension method appends its own action to that same list. Two
    /// things step outside it. A host that itself calls
    /// <c>PostConfigure&lt;HttpClientFactoryOptions&gt;(HttpClientName, …)</c> and inserts at
    /// the head reverts to dependency-injection registration order between the two post-configures,
    /// and can therefore be overridden rather than override. An
    /// <see cref="IHttpMessageHandlerBuilderFilter"/> that assigns
    /// <see cref="HttpMessageHandlerBuilder.PrimaryHandler"/> before calling the next filter runs
    /// ahead of every builder action, so the handler it supplied keeps its non-TLS settings while
    /// its <see cref="SslClientAuthenticationOptions"/> are replaced wholesale.
    /// </para>
    /// <para>
    /// One exception to host-wins is not ours to fix: a host setting
    /// <see cref="SslClientAuthenticationOptions.CertificateRevocationCheckMode"/> is silently
    /// overridden by the chain policy that <see cref="TlsOptions.CertificateAuthorities"/> installs,
    /// because .NET reads revocation from the chain policy once one is present. Ask for revocation
    /// checking through <see cref="TlsOptions.RevocationMode"/> instead.
    /// </para>
    /// </remarks>
    public const string HttpClientName = "Canton.Ledger.Rest";

    /// <summary>
    /// Registers the supported JSON Ledger API adapter as
    /// <see cref="Canton.Ledger.Abstractions.ICantonLedgerClient"/>, <see cref="ILedgerClient"/>,
    /// <see cref="ILedgerReader"/>, <see cref="ILedgerWriter"/> and <see cref="ILedgerStreamer"/>
    /// (all <see cref="ServiceLifetime.Transient"/>, because the adapter is a thin per-resolution wrapper
    /// over the shared <see cref="HttpClient"/>)
    /// and binds <see cref="RestLedgerClientOptions"/> from the provided configuration section.
    /// Options are validated at startup.
    /// It also registers <see cref="IAdminClient"/> as a fallback <see cref="ServiceLifetime.Singleton"/>: one
    /// registered before it is kept, and the gRPC transport's <c>AddAdminClient</c> or <c>AddCantonLedger</c>
    /// takes precedence whether it is called before or after. Over the JSON Ledger API its
    /// <see cref="IAdminClient.ListKnownPackagesAsync"/>
    /// throws <see cref="NotSupportedException"/>, because the participant serves no route for it.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">
    /// A configuration section containing <see cref="RestLedgerClientOptions"/> values
    /// (e.g., <c>configuration.GetSection("Canton:Rest")</c>).
    /// </param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddRestLedgerClient(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        AddRestLedgerOptions(services, configuration);

        return AddLedgerReaderAdapter(services);
    }

    /// <summary>
    /// Registers the supported JSON Ledger API adapter as
    /// <see cref="Canton.Ledger.Abstractions.ICantonLedgerClient"/>, <see cref="ILedgerClient"/>,
    /// <see cref="ILedgerReader"/>, <see cref="ILedgerWriter"/> and <see cref="ILedgerStreamer"/>
    /// (all <see cref="ServiceLifetime.Transient"/>, because the adapter is a thin per-resolution wrapper
    /// over the shared <see cref="HttpClient"/>),
    /// binds <see cref="RestLedgerClientOptions"/> from the provided configuration section, and
    /// auto-registers <see cref="ITokenProvider"/> as a
    /// <see cref="Canton.Ledger.Kernel.Authentication.TokenGeneration.ClientCredentialsProvider"/>
    /// from the auth configuration section.
    /// If an <see cref="ITokenProvider"/> is already registered, the existing registration is kept.
    /// It also registers <see cref="IAdminClient"/> as a fallback <see cref="ServiceLifetime.Singleton"/>: one
    /// registered before it is kept, and the gRPC transport's <c>AddAdminClient</c> or <c>AddCantonLedger</c>
    /// takes precedence whether it is called before or after. Over the JSON Ledger API its
    /// <see cref="IAdminClient.ListKnownPackagesAsync"/>
    /// throws <see cref="NotSupportedException"/>, because the participant serves no route for it.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">
    /// A configuration section containing <see cref="RestLedgerClientOptions"/> values
    /// (e.g., <c>configuration.GetSection("Canton:Rest")</c>).
    /// </param>
    /// <param name="authConfiguration">
    /// A configuration section containing <see cref="Canton.Ledger.Kernel.Authentication.TokenGeneration.ClientCredentialsOptions"/> values
    /// (e.g., <c>configuration.GetSection("Canton:Auth")</c>).
    /// </param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddRestLedgerClient(
        this IServiceCollection services,
        IConfiguration configuration,
        IConfiguration authConfiguration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(authConfiguration);

        services.AddCantonAuth(authConfiguration);

        return services.AddRestLedgerClient(configuration);
    }

    /// <summary>
    /// Registers the supported JSON Ledger API adapter as
    /// <see cref="Canton.Ledger.Abstractions.ICantonLedgerClient"/>, <see cref="ILedgerClient"/>,
    /// <see cref="ILedgerReader"/>, <see cref="ILedgerWriter"/> and <see cref="ILedgerStreamer"/>
    /// (all <see cref="ServiceLifetime.Transient"/>, because the adapter is a thin per-resolution wrapper
    /// over the shared <see cref="HttpClient"/>)
    /// and configures <see cref="RestLedgerClientOptions"/> using the provided action delegate.
    /// Options are validated at startup.
    /// It also registers <see cref="IAdminClient"/> as a fallback <see cref="ServiceLifetime.Singleton"/>: one
    /// registered before it is kept, and the gRPC transport's <c>AddAdminClient</c> or <c>AddCantonLedger</c>
    /// takes precedence whether it is called before or after. Over the JSON Ledger API its
    /// <see cref="IAdminClient.ListKnownPackagesAsync"/>
    /// throws <see cref="NotSupportedException"/>, because the participant serves no route for it.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">An action to configure <see cref="RestLedgerClientOptions"/>.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddRestLedgerClient(this IServiceCollection services, Action<RestLedgerClientOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        AddRestLedgerOptions(services, configure);

        return AddLedgerReaderAdapter(services);
    }

    /// <summary>
    /// Registers the low-level Refitter-generated JSON Ledger API interfaces from
    /// <c>Canton.Ledger.Rest.Client.Raw</c> (and the hand-authored off-spec interfaces) and binds
    /// <see cref="RestLedgerClientOptions"/> from the provided configuration section. Options are
    /// validated at startup. Prefer <see cref="AddRestLedgerClient(IServiceCollection, IConfiguration)"/>
    /// for the supported adapter.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">
    /// A configuration section containing <see cref="RestLedgerClientOptions"/> values
    /// (e.g., <c>configuration.GetSection("Canton:Rest")</c>).
    /// </param>
    /// <returns>The service collection for chaining.</returns>
    [Experimental(CantonRestDiagnostics.ExperimentalDiagnosticId)]
    public static IServiceCollection AddRestLedgerRawApis(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        AddRestLedgerOptions(services, configuration);

        return AddRawApis(services);
    }

    /// <summary>
    /// Registers the low-level Refitter-generated JSON Ledger API interfaces from
    /// <c>Canton.Ledger.Rest.Client.Raw</c> (and the hand-authored off-spec interfaces), binds
    /// <see cref="RestLedgerClientOptions"/> from the provided configuration section, and
    /// auto-registers <see cref="ITokenProvider"/> as a
    /// <see cref="Canton.Ledger.Kernel.Authentication.TokenGeneration.ClientCredentialsProvider"/>
    /// from the auth configuration section.
    /// If an <see cref="ITokenProvider"/> is already registered, the existing registration is kept.
    /// Prefer <see cref="AddRestLedgerClient(IServiceCollection, IConfiguration, IConfiguration)"/>
    /// for the supported adapter.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">
    /// A configuration section containing <see cref="RestLedgerClientOptions"/> values
    /// (e.g., <c>configuration.GetSection("Canton:Rest")</c>).
    /// </param>
    /// <param name="authConfiguration">
    /// A configuration section containing <see cref="Canton.Ledger.Kernel.Authentication.TokenGeneration.ClientCredentialsOptions"/> values
    /// (e.g., <c>configuration.GetSection("Canton:Auth")</c>).
    /// </param>
    /// <returns>The service collection for chaining.</returns>
    [Experimental(CantonRestDiagnostics.ExperimentalDiagnosticId)]
    public static IServiceCollection AddRestLedgerRawApis(
        this IServiceCollection services,
        IConfiguration configuration,
        IConfiguration authConfiguration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(authConfiguration);

        services.AddCantonAuth(authConfiguration);

        return services.AddRestLedgerRawApis(configuration);
    }

    /// <summary>
    /// Registers the low-level Refitter-generated JSON Ledger API interfaces from
    /// <c>Canton.Ledger.Rest.Client.Raw</c> (and the hand-authored off-spec interfaces) and configures
    /// <see cref="RestLedgerClientOptions"/> using the provided action delegate. Options are
    /// validated at startup. Prefer <see cref="AddRestLedgerClient(IServiceCollection, Action{RestLedgerClientOptions})"/>
    /// for the supported adapter.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">An action to configure <see cref="RestLedgerClientOptions"/>.</param>
    /// <returns>The service collection for chaining.</returns>
    [Experimental(CantonRestDiagnostics.ExperimentalDiagnosticId)]
    public static IServiceCollection AddRestLedgerRawApis(this IServiceCollection services, Action<RestLedgerClientOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        AddRestLedgerOptions(services, configure);

        return AddRawApis(services);
    }

    private static IServiceCollection AddLedgerReaderAdapter(IServiceCollection services)
    {
        AddRestLedgerCore(services);
        AddStreamWindowIdleTimeoutCapValidation(services);

        services.AddLedgerAdapter(
            static sp => new RestLedgerClient(
                sp.GetRequiredService<IHttpClientFactory>(),
                sp.GetRequiredService<IOptions<RestLedgerClientOptions>>(),
                sp.GetService<ILogger<RestLedgerClient>>()),
            ServiceLifetime.Transient);

        services.TryAddFallbackAdminClient(static sp => new RestAdminClient(
            sp.GetRequiredService<IHttpClientFactory>(),
            sp.GetService<ILogger<RestAdminClient>>(),
            sp.GetRequiredService<IOptions<RestLedgerClientOptions>>()));

        return services;
    }

    private static IServiceCollection AddRawApis(IServiceCollection services)
    {
        AddRestLedgerCore(services);

#pragma warning disable CANTONREST001
        AddApi<ICommandServiceApi>(services);
        AddApi<ICommandSubmissionServiceApi>(services);
        AddApi<ICommandCompletionServiceApi>(services);
        AddApi<IContractServiceApi>(services);
        AddApi<IEventQueryServiceApi>(services);
        AddApi<IIdentityProviderConfigServiceApi>(services);
        AddApi<IInteractiveSubmissionServiceApi>(services);
        AddApi<IJoseServiceApi>(services);
        AddApi<IPackageManagementServiceApi>(services);
        AddApi<IPackageServiceApi>(services);
        AddApi<IPartyManagementServiceApi>(services);
        AddApi<IStateServiceApi>(services);
        AddApi<IUpdateServiceApi>(services);
        AddApi<IUserManagementServiceApi>(services);
        AddApi<IVersionServiceApi>(services);

        AddApi<IAuthenticatedUserApi>(services);
        AddApi<IDarApi>(services);
        AddApi<IHealthApi>(services);
        AddApi<IPackageApi>(services);
        AddApi<IPartyManagementApi>(services);
        AddApi<IUserManagementApi>(services);
#pragma warning restore CANTONREST001

        return services;
    }

    private static IServiceCollection AddRestLedgerCore(IServiceCollection services)
    {
        if (services.Any(descriptor => descriptor.ServiceType == typeof(RestApisRegisteredMarker)))
            return services;
        services.AddSingleton<RestApisRegisteredMarker>();

        services.TryAddSingleton(ITokenProvider.None);
        services.TryAddTransient(static sp => new BearerTokenHandler(
            sp.GetRequiredService<ITokenProvider>(),
            sp.GetService<ILogger<BearerTokenHandler>>()));
        services.TryAddTransient<RestActivityHandler>();
        services.TryAddTransient<RestAttemptTimeoutHandler>();
        services.TryAddTransient(static sp => new RestRetryHandler(
            sp.GetRequiredService<IOptions<RestLedgerClientOptions>>()));

        services.AddHttpClient(HttpClientName)
            .ConfigureHttpClient(static (sp, client) =>
            {
                var options = sp.GetRequiredService<IOptions<RestLedgerClientOptions>>().Value;
                client.BaseAddress = new Uri(options.HttpAddress, UriKind.Absolute);
            })
            .AddHttpMessageHandler<RestRetryHandler>()
            .AddHttpMessageHandler<RestAttemptTimeoutHandler>()
            .AddHttpMessageHandler<BearerTokenHandler>()
            .AddHttpMessageHandler<RestActivityHandler>();

        return services;
    }

    private static void AddApi<TApi>(IServiceCollection services) where TApi : class =>
        services.TryAddTransient(static sp =>
        {
            var client = sp.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientName);
            var maxResponseBodyBytes = sp.GetRequiredService<IOptions<RestLedgerClientOptions>>().Value.MaxResponseBodyBytes;
            return RestService.ForGenerated<TApi>(client, CreateRefitSettings(client, maxResponseBodyBytes));
        });

    internal static RefitSettings CreateRefitSettings(HttpClient client, long maxResponseBodyBytes)
    {
        var settings = RestRefitSettings.Create();
        settings.ResponseBodyTimeout = client.Timeout == Timeout.InfiniteTimeSpan ? null : client.Timeout;
        settings.MaxResponseContentLength = (int)Math.Min(maxResponseBodyBytes, int.MaxValue);
        return settings;
    }

    private static void AddRestLedgerOptions(IServiceCollection services, IConfiguration configuration)
    {
        if (services.Any(d => d.ServiceType == typeof(RestOptionsRegisteredMarker)))
            return;
        services.AddSingleton<RestOptionsRegisteredMarker>();
        services.AddValidatedOptions<RestLedgerClientOptions>(configuration)
            .ValidateDataAnnotations();
        AddTypedTls(services);
        AddAuthTlsValidation(services);
    }

    private static void AddRestLedgerOptions(IServiceCollection services, Action<RestLedgerClientOptions> configure)
    {
        if (services.Any(d => d.ServiceType == typeof(RestOptionsRegisteredMarker)))
            return;
        services.AddSingleton<RestOptionsRegisteredMarker>();
        services.AddValidatedOptions<RestLedgerClientOptions>(configure)
            .ValidateDataAnnotations();
        AddTypedTls(services);
        AddAuthTlsValidation(services);
    }

    private static void AddTypedTls(IServiceCollection services) =>
        services.AddOptions<HttpClientFactoryOptions>(HttpClientName)
            .PostConfigure<IOptions<RestLedgerClientOptions>>(static (factoryOptions, ledgerOptions) =>
            {
                var sslOptions = SslClientAuthenticationOptionsFactory.Create(ledgerOptions.Value.Tls);

                factoryOptions.HttpMessageHandlerBuilderActions.Insert(0, builder =>
                {
                    var handler = builder.PrimaryHandler as SocketsHttpHandler
                        ?? new SocketsHttpHandler { PooledConnectionLifetime = factoryOptions.HandlerLifetime };
                    handler.SslOptions = sslOptions;
                    handler.AllowAutoRedirect = false;
                    builder.PrimaryHandler = handler;
                });
            });

    private static void AddStreamWindowIdleTimeoutCapValidation(IServiceCollection services)
    {
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<HttpClientFactoryOptions>, StreamWindowIdleTimeoutCapValidator>());
        services.AddOptions<HttpClientFactoryOptions>(HttpClientName).ValidateOnStart();
    }

    private static void AddAuthTlsValidation(IServiceCollection services) =>
        services.AddAuthTlsValidation<RestLedgerClientOptions>(options => options.Tls, "RestLedgerClientOptions");

    private sealed class RestApisRegisteredMarker;
    private sealed class RestOptionsRegisteredMarker;
}
