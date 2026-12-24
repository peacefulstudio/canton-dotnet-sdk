// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Canton.Ledger.Grpc.Client.Tests;

/// <summary>
/// Two real loopback HTTP/2-cleartext (h2c) endpoints: the first answers every request with the given
/// redirect status to the second, which records the path of every request it receives. Redirect
/// following happens inside <see cref="System.Net.Http.SocketsHttpHandler"/>, below any handler a
/// test could substitute, and <c>Grpc.Net.Client</c> requires a genuine HTTP/2 connection, so only
/// real sockets can observe whether a call is sent to the redirect target.
/// </summary>
internal sealed class RedirectingH2cServers : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentQueue<string> _targetRequestPaths = new();

    private RedirectingH2cServers(WebApplication app, string redirectorAddress, string targetAddress)
    {
        _app = app;
        RedirectorAddress = redirectorAddress;
        TargetAddress = targetAddress;
    }

    internal string RedirectorAddress { get; }

    internal string TargetAddress { get; }

    internal IReadOnlyCollection<string> TargetRequestPaths => _targetRequestPaths;

    internal static async Task<RedirectingH2cServers> StartAsync(int redirectStatusCode)
    {
        var redirectorPort = GetFreeTcpPort();
        var targetPort = GetFreeTcpPort();
        var targetAddress = $"http://127.0.0.1:{targetPort}";

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.ListenLocalhost(redirectorPort, listen => listen.Protocols = HttpProtocols.Http2);
            options.ListenLocalhost(targetPort, listen => listen.Protocols = HttpProtocols.Http2);
        });

        var app = builder.Build();
        var servers = new RedirectingH2cServers(app, $"http://127.0.0.1:{redirectorPort}", targetAddress);

        app.Run(context =>
        {
            if (context.Request.Host.Port == targetPort)
            {
                servers._targetRequestPaths.Enqueue(context.Request.Path.Value!);
                context.Response.StatusCode = StatusCodes.Status200OK;
            }
            else
            {
                context.Response.StatusCode = redirectStatusCode;
                context.Response.Headers.Location = $"{targetAddress}{context.Request.Path}";
            }

            return Task.CompletedTask;
        });

        await app.StartAsync().ConfigureAwait(false);
        return servers;
    }

    private static int GetFreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync().ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
    }
}
