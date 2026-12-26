// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Diagnostics;
using Canton.Ledger.Kernel.Telemetry;
using Daml.Runtime.Outcomes;
using Google.Protobuf.Reflection;
using Grpc.Core;
using RuntimeCommands = Daml.Runtime.Commands;

namespace Canton.Ledger.Grpc.Client;

internal static class ActivityHelper
{
    internal const string RpcSystem = "rpc.system";
    internal const string RpcService = "rpc.service";
    internal const string RpcMethod = "rpc.method";
    internal const string ServerAddress = SemanticConventions.ServerAddress;
    internal const string ServerPort = SemanticConventions.ServerPort;
    internal const string RpcGrpcStatusCode = "rpc.grpc.status_code";
    internal const string ErrorType = SemanticConventions.ErrorType;
    internal const string CommittedUndecodableErrorType = "CommittedUndecodable";

    internal const int DefaultHttpsPort = 443;
    internal const int DefaultHttpPort = 80;

    internal static (string Address, int Port) ParseServerEndpoint(string grpcAddress)
    {
        if (!Uri.TryCreate(grpcAddress, UriKind.Absolute, out var uri) || !IsHttpScheme(uri.Scheme))
        {
            throw new ArgumentException(
                $"gRPC endpoint must be an absolute 'http'/'https' URL (e.g. \"https://localhost:5001\"), but was \"{grpcAddress}\".",
                nameof(grpcAddress));
        }

        if (string.IsNullOrEmpty(uri.Host))
        {
            throw new ArgumentException(
                $"gRPC endpoint must have a non-empty host (e.g. \"https://localhost:5001\"), but was \"{grpcAddress}\".",
                nameof(grpcAddress));
        }

        var port = uri.Port < 0 ? DefaultPortForScheme(uri.Scheme) : uri.Port;
        return (uri.Host, port);
    }

    private static bool IsHttpScheme(string scheme) =>
        scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
        || scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    private static int DefaultPortForScheme(string scheme) =>
        scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            ? DefaultHttpsPort
            : DefaultHttpPort;

    public static void SetGrpcCallTags(
        this Activity? activity,
        ServiceDescriptor service,
        string method,
        string serverAddress,
        int serverPort)
    {
        if (activity is null) return;

        activity.SetTag(RpcSystem, "grpc");
        activity.SetTag(RpcService, service.FullName);
        activity.SetTag(RpcMethod, method);
        activity.SetTag(ServerAddress, serverAddress);
        activity.SetTag(ServerPort, serverPort);
    }

    internal static void SetSubmitterTags(
        this Activity? activity,
        RuntimeCommands.SubmitterInfo submitter,
        LedgerClientOptions options)
    {
        if (activity is null || !options.EmitPartyAndContractSpanTags) return;

        activity.SetTag(LedgerActivityTagNames.CantonSubmitterActAs, string.Join(",", submitter.ActAs.Select(p => p.Value)));
        if (submitter.ReadAs.Count > 0)
        {
            activity.SetTag(LedgerActivityTagNames.CantonSubmitterReadAs, string.Join(",", submitter.ReadAs.Select(p => p.Value)));
        }
    }

    internal static void SetIdentifierTag(
        this Activity? activity,
        LedgerClientOptions options,
        string name,
        string value)
    {
        if (options.EmitPartyAndContractSpanTags) activity?.SetTag(name, value);
    }

    internal static string StatusDescriptionOf(this LedgerClientOptions options, RpcException exception) =>
        options.EmitPartyAndContractSpanTags ? exception.Status.Detail : exception.StatusCode.ToString();

    internal static string StatusDescriptionOf(this LedgerClientOptions options, Exception exception) =>
        options.EmitPartyAndContractSpanTags ? exception.Message : exception.GetType().Name;

    internal static string StatusDescriptionOf(this LedgerClientOptions options, TransportStatus status, string message) =>
        options.EmitPartyAndContractSpanTags ? message : DetailFreeDescriptionOf(status, message);

    internal static string DetailFreeDescriptionOf(TransportStatus status, string message) =>
        status is TransportStatus.NoResponse ? message : ErrorTypeOf(status);

    internal static string StatusDescriptionOfCommittedUndecodable(this LedgerClientOptions options, string message) =>
        options.EmitPartyAndContractSpanTags ? message : CommittedUndecodableErrorType;

    public static void RecordGrpcError(this Activity? activity, RpcException exception, LedgerClientOptions options)
    {
        if (activity is null) return;

        activity.SetStatus(ActivityStatusCode.Error, options.StatusDescriptionOf(exception));
        activity.SetTag(RpcGrpcStatusCode, (int)exception.StatusCode);
        activity.SetTag(ErrorType, exception.StatusCode.ToString());
    }

    public static void RecordDamlError(this Activity? activity, string errorId)
    {
        if (activity is null) return;

        activity.SetStatus(ActivityStatusCode.Error, errorId);
        activity.SetTag(ErrorType, errorId);
    }

    public static void RecordInfraError(this Activity? activity, TransportStatus status, string message)
    {
        if (activity is null) return;

        activity.SetStatus(ActivityStatusCode.Error, message);
        if (status is TransportStatus.Grpc grpc)
        {
            activity.SetTag(RpcGrpcStatusCode, (int)grpc.StatusCode);
        }

        activity.SetTag(ErrorType, ErrorTypeOf(status));
    }

    public static void RecordCommittedUndecodable(this Activity? activity, string message)
    {
        if (activity is null) return;

        activity.SetStatus(ActivityStatusCode.Error, message);
        activity.SetTag(ErrorType, CommittedUndecodableErrorType);
    }

    private static string ErrorTypeOf(TransportStatus status) =>
        status is TransportStatus.Grpc grpc ? grpc.StatusCode.ToString() : status.GetType().Name;
}
