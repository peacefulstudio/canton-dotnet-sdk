// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Canton.Ledger.Grpc.Client.Tests;

/// <summary>
/// A real loopback HTTP/2-cleartext (h2c) server backing the gRPC traceparent propagation test.
/// A stub <see cref="HttpMessageHandler"/> cannot observe header injection, because that
/// injection happens inside <see cref="System.Net.Http.SocketsHttpHandler"/> itself, below any
/// handler a test could substitute — and <c>Grpc.Net.Client</c> requires a genuine HTTP/2
/// connection, which only a real server provides.
/// </summary>
internal sealed class LoopbackH2cServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly TaskCompletionSource<string?> _captured =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<string?> _capturedTimeout =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private int _requestCount;

    private LoopbackH2cServer(WebApplication app, string grpcAddress)
    {
        _app = app;
        GrpcAddress = grpcAddress;
    }

    internal string GrpcAddress { get; }

    internal int RequestCount => Volatile.Read(ref _requestCount);

    internal Task<string?> CapturedGrpcTimeout => _capturedTimeout.Task;

    internal Task<string?> CapturedTraceparent => _captured.Task;

    internal static Task<LoopbackH2cServer> StartAsync() =>
        StartAsync(context =>
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            return Task.CompletedTask;
        });

    internal static Task<LoopbackH2cServer> StartAnsweringOneMessageAsync(int messageBytes) =>
        StartAsync(async context =>
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "application/grpc";
            var frame = new byte[5 + messageBytes];
            BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(1), (uint)messageBytes);
            await context.Response.Body.WriteAsync(frame, context.RequestAborted).ConfigureAwait(false);
            context.Response.AppendTrailer("grpc-status", "0");
        });

    internal static Task<LoopbackH2cServer> StartRefusingAsync(int grpcStatus, string grpcMessage) =>
        StartAsync(context =>
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = "application/grpc";
            context.Response.Headers["grpc-status"] = grpcStatus.ToString(CultureInfo.InvariantCulture);
            context.Response.Headers["grpc-message"] = grpcMessage;
            return Task.CompletedTask;
        });

    private static async Task<LoopbackH2cServer> StartAsync(RequestDelegate respond)
    {
        var port = GetFreeTcpPort();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options =>
            options.ListenLocalhost(port, listenOptions => listenOptions.Protocols = HttpProtocols.Http2));

        var app = builder.Build();
        var server = new LoopbackH2cServer(app, $"http://127.0.0.1:{port}");

        app.Run(context =>
        {
            server._captured.TrySetResult(context.Request.Headers["traceparent"]);
            server._capturedTimeout.TrySetResult(context.Request.Headers["grpc-timeout"]);
            Interlocked.Increment(ref server._requestCount);
            return respond(context);
        });

        await app.StartAsync().ConfigureAwait(false);
        return server;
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
