// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Canton.Ledger.Abstractions;
using Google.Protobuf.Reflection;
using Xunit;

namespace Canton.Ledger.Grpc.Client.Tests;

/// <summary>
/// Fails when an RPC of the vendored Ledger API protos has neither a typed wrapper nor a recorded exclusion.
/// The RPCs are read from the generated service descriptors, so a Canton bump that adds one is caught the
/// moment the stubs regenerate. "The Ledger API" here is every service the <c>Canton.Ledger.Grpc</c> assembly
/// generates, and that assembly is built only from the <c>com/daml/ledger/api/v2</c> tree of the
/// <c>ledger-api-proto</c> jar: the admin, interactive and testing services are in, and a service from any
/// other proto package is neither silently in nor silently out, it fails
/// <see cref="Every_generated_service_belongs_to_the_ledger_api_package_tree"/> until someone decides.
/// </summary>
public class GrpcRpcCoverageTests
{
    private const string LedgerApiPackage = "com.daml.ledger.api.v2";

    private const string ReadmeDirectory = "readmes";

    private static readonly Regex GrpcReadmeCoverage =
        new(@"typed\s+clients\s+cover\s+(?<typed>\d+)\s+of\s+the\s+(?<total>\d+)\s+RPCs", RegexOptions.IgnoreCase);

    private static readonly Regex RestReadmeCoverage =
        new(@"of\s+the\s+(?<total>\d+)\s+RPCs\s+in\s+the\s+pinned\s+protos,\s+spread\s+over\s+(?<services>\d+)\s+service\s+protos", RegexOptions.IgnoreCase);

    private const string AlphaRuling =
        "Owner ruling of 2026-12-10: the experimental PartyManagementAlphaService stays raw-only "
        + "(src/Canton.Ledger.Grpc.Client/README.md, section 'Raw gRPC Stubs (Escape Hatch)')";

    private const string AlphaReason =
        "An RPC of the experimental PartyManagementAlphaService, whose shape Canton may still change; "
        + "reached through IGrpcCallInvokerFactory instead";

    private static readonly IReadOnlyDictionary<string, Type> WrapperInterfaces = new Dictionary<string, Type>(StringComparer.Ordinal)
    {
        ["ICantonLedgerClient"] = typeof(ICantonLedgerClient),
        ["IAdminClient"] = typeof(IAdminClient),
    };

    private static readonly SortedDictionary<string, string> TypedWrappers = new(StringComparer.Ordinal)
    {
        ["com.daml.ledger.api.v2.CommandCompletionService/CompletionStream"] = "ICantonLedgerClient.CompletionStreamAsync",
        ["com.daml.ledger.api.v2.CommandCompletionService/GetCompletionByHash"] = "ICantonLedgerClient.GetCompletionByHashAsync",
        ["com.daml.ledger.api.v2.CommandCompletionService/GetCompletions"] = "ICantonLedgerClient.GetCompletionsAsync",
        ["com.daml.ledger.api.v2.CommandService/SubmitAndWait"] = "ICantonLedgerClient.SubmitAndWaitAsync",
        ["com.daml.ledger.api.v2.CommandService/SubmitAndWaitForReassignment"] = "ICantonLedgerClient.TrySubmitAndWaitForReassignmentAsync",
        ["com.daml.ledger.api.v2.CommandService/SubmitAndWaitForTransaction"] = "ICantonLedgerClient.TrySubmitAndWaitForTransactionAsync",
        ["com.daml.ledger.api.v2.CommandSubmissionService/Submit"] = "ICantonLedgerClient.SubmitAsync",
        ["com.daml.ledger.api.v2.CommandSubmissionService/SubmitReassignment"] = "ICantonLedgerClient.SubmitReassignmentAsync",
        ["com.daml.ledger.api.v2.ContractService/GetContract"] = "ICantonLedgerClient.GetContractAsync",
        ["com.daml.ledger.api.v2.EventQueryService/GetEventsByContractId"] = "ICantonLedgerClient.GetEventsByContractIdAsync",
        ["com.daml.ledger.api.v2.JoseService/GetJwks"] = "ICantonLedgerClient.GetJwksAsync",
        ["com.daml.ledger.api.v2.PackageService/GetPackage"] = "IAdminClient.GetPackageAsync",
        ["com.daml.ledger.api.v2.PackageService/GetPackageStatus"] = "IAdminClient.GetPackageStatusAsync",
        ["com.daml.ledger.api.v2.PackageService/ListPackages"] = "IAdminClient.ListPackagesAsync",
        ["com.daml.ledger.api.v2.PackageService/ListVettedPackages"] = "IAdminClient.ListVettedPackagesAsync",
        ["com.daml.ledger.api.v2.StateService/ConvertRecordTimeToOffset"] = "ICantonLedgerClient.ConvertRecordTimeToOffsetAsync",
        ["com.daml.ledger.api.v2.StateService/GetActiveContracts"] = "ICantonLedgerClient.SubscribeActiveAsync",
        ["com.daml.ledger.api.v2.StateService/GetActiveContractsPage"] = "ICantonLedgerClient.GetActiveContractsPageAsync",
        ["com.daml.ledger.api.v2.StateService/GetConnectedSynchronizers"] = "ICantonLedgerClient.GetConnectedSynchronizersAsync",
        ["com.daml.ledger.api.v2.StateService/GetLatestPrunedOffsets"] = "ICantonLedgerClient.GetLatestPrunedOffsetsAsync",
        ["com.daml.ledger.api.v2.StateService/GetLedgerEnd"] = "ICantonLedgerClient.GetLedgerEndAsync",
        ["com.daml.ledger.api.v2.UpdateService/GetUpdateByHash"] = "ICantonLedgerClient.GetUpdateByHashAsync",
        ["com.daml.ledger.api.v2.UpdateService/GetUpdateById"] = "ICantonLedgerClient.GetUpdateByIdAsync",
        ["com.daml.ledger.api.v2.UpdateService/GetUpdateByOffset"] = "ICantonLedgerClient.GetUpdateByOffsetAsync",
        ["com.daml.ledger.api.v2.UpdateService/GetUpdates"] = "ICantonLedgerClient.SubscribeAsync",
        ["com.daml.ledger.api.v2.UpdateService/GetUpdatesPage"] = "ICantonLedgerClient.GetUpdatesPageAsync",
        ["com.daml.ledger.api.v2.VersionService/GetLedgerApiVersion"] = "ICantonLedgerClient.GetLedgerApiVersionAsync",
        ["com.daml.ledger.api.v2.admin.CommandInspectionService/GetCommandStatus"] = "IAdminClient.GetCommandStatusAsync",
        ["com.daml.ledger.api.v2.admin.IdentityProviderConfigService/CreateIdentityProviderConfig"] = "IAdminClient.CreateIdentityProviderConfigAsync",
        ["com.daml.ledger.api.v2.admin.IdentityProviderConfigService/DeleteIdentityProviderConfig"] = "IAdminClient.DeleteIdentityProviderConfigAsync",
        ["com.daml.ledger.api.v2.admin.IdentityProviderConfigService/GetIdentityProviderConfig"] = "IAdminClient.GetIdentityProviderConfigAsync",
        ["com.daml.ledger.api.v2.admin.IdentityProviderConfigService/ListIdentityProviderConfigs"] = "IAdminClient.ListIdentityProviderConfigsAsync",
        ["com.daml.ledger.api.v2.admin.IdentityProviderConfigService/UpdateIdentityProviderConfig"] = "IAdminClient.UpdateIdentityProviderConfigAsync",
        ["com.daml.ledger.api.v2.admin.PackageManagementService/ListKnownPackages"] = "IAdminClient.ListKnownPackagesAsync",
        ["com.daml.ledger.api.v2.admin.PackageManagementService/UpdateVettedPackages"] = "IAdminClient.UpdateVettedPackagesAsync",
        ["com.daml.ledger.api.v2.admin.PackageManagementService/UploadDarFile"] = "IAdminClient.UploadDarAsync",
        ["com.daml.ledger.api.v2.admin.PackageManagementService/ValidateDarFile"] = "IAdminClient.ValidateDarAsync",
        ["com.daml.ledger.api.v2.admin.ParticipantPruningService/Prune"] = "IAdminClient.PruneAsync",
        ["com.daml.ledger.api.v2.admin.PartyManagementService/AllocateExternalParty"] = "IAdminClient.AllocateExternalPartyAsync",
        ["com.daml.ledger.api.v2.admin.PartyManagementService/AllocateParty"] = "IAdminClient.AllocatePartyAsync",
        ["com.daml.ledger.api.v2.admin.PartyManagementService/GenerateExternalPartyTopology"] = "IAdminClient.GenerateExternalPartyTopologyAsync",
        ["com.daml.ledger.api.v2.admin.PartyManagementService/GetParticipantId"] = "IAdminClient.GetParticipantIdAsync",
        ["com.daml.ledger.api.v2.admin.PartyManagementService/GetParties"] = "IAdminClient.GetPartiesAsync",
        ["com.daml.ledger.api.v2.admin.PartyManagementService/ListKnownParties"] = "IAdminClient.ListKnownPartiesAsync",
        ["com.daml.ledger.api.v2.admin.PartyManagementService/UpdatePartyDetails"] = "IAdminClient.UpdatePartyDetailsAsync",
        ["com.daml.ledger.api.v2.admin.PartyManagementService/UpdatePartyIdentityProviderId"] = "IAdminClient.UpdatePartyIdentityProviderIdAsync",
        ["com.daml.ledger.api.v2.admin.UserManagementService/CreateUser"] = "IAdminClient.CreateUserAsync",
        ["com.daml.ledger.api.v2.admin.UserManagementService/DeleteUser"] = "IAdminClient.DeleteUserAsync",
        ["com.daml.ledger.api.v2.admin.UserManagementService/GetUser"] = "IAdminClient.GetUserAsync",
        ["com.daml.ledger.api.v2.admin.UserManagementService/GrantUserRights"] = "IAdminClient.GrantUserRightsAsync",
        ["com.daml.ledger.api.v2.admin.UserManagementService/ListUserRights"] = "IAdminClient.ListUserRightsAsync",
        ["com.daml.ledger.api.v2.admin.UserManagementService/ListUsers"] = "IAdminClient.ListUsersAsync",
        ["com.daml.ledger.api.v2.admin.UserManagementService/RevokeUserRights"] = "IAdminClient.RevokeUserRightsAsync",
        ["com.daml.ledger.api.v2.admin.UserManagementService/UpdateUser"] = "IAdminClient.UpdateUserAsync",
        ["com.daml.ledger.api.v2.admin.UserManagementService/UpdateUserIdentityProviderId"] = "IAdminClient.UpdateUserIdentityProviderIdAsync",
        ["com.daml.ledger.api.v2.interactive.InteractiveSubmissionService/ExecuteSubmission"] = "ICantonLedgerClient.ExecuteSubmissionAsync",
        ["com.daml.ledger.api.v2.interactive.InteractiveSubmissionService/ExecuteSubmissionAndWait"] = "ICantonLedgerClient.ExecuteSubmissionAndWaitAsync",
        ["com.daml.ledger.api.v2.interactive.InteractiveSubmissionService/ExecuteSubmissionAndWaitForTransaction"] = "ICantonLedgerClient.ExecuteSubmissionAndWaitForTransactionAsync",
        ["com.daml.ledger.api.v2.interactive.InteractiveSubmissionService/GetPreferredPackages"] = "ICantonLedgerClient.GetPreferredPackagesAsync",
        ["com.daml.ledger.api.v2.interactive.InteractiveSubmissionService/PrepareSubmission"] = "ICantonLedgerClient.PrepareSubmissionAsync",
        ["com.daml.ledger.api.v2.testing.TimeService/GetTime"] = "IAdminClient.GetTimeAsync",
        ["com.daml.ledger.api.v2.testing.TimeService/SetTime"] = "IAdminClient.SetTimeAsync",
    };

    private static readonly SortedDictionary<string, RpcExclusion> Exclusions = new(StringComparer.Ordinal)
    {
        ["com.daml.ledger.api.v2.admin.PartyManagementAlphaService/AuthorizePartyUpdate"] =
            new(ExclusionKind.RawOnly, AlphaReason, AlphaRuling),
        ["com.daml.ledger.api.v2.admin.PartyManagementAlphaService/GeneratePartyTopologyUpdate"] =
            new(ExclusionKind.RawOnly, AlphaReason, AlphaRuling),
        ["com.daml.ledger.api.v2.admin.PartyManagementAlphaService/GetAddPartyStatus"] =
            new(ExclusionKind.RawOnly, AlphaReason, AlphaRuling),
    };

    [Fact]
    public void Every_generated_service_belongs_to_the_ledger_api_package_tree()
    {
        var outside = GeneratedServices()
            .Where(service => service.File.Package != LedgerApiPackage && !service.File.Package.StartsWith(LedgerApiPackage + ".", StringComparison.Ordinal))
            .Select(service => service.FullName)
            .Order(StringComparer.Ordinal)
            .ToList();

        outside.Should().BeEmpty(
            "Canton.Ledger.Grpc generates stubs for services outside the com.daml.ledger.api.v2 tree, which the "
            + "typed clients were never scoped to. Decide whether they belong to the Ledger API surface: if they do, "
            + "extend LedgerApiPackage here and wrap or exclude their RPCs; if they do not, drop them from the "
            + "Protobuf items of src/Canton.Ledger.Grpc/Canton.Ledger.Grpc.csproj");
    }

    [Fact]
    public void Every_rpc_has_a_typed_wrapper_or_a_recorded_exclusion()
    {
        var failures = AccountingFailures(GeneratedRpcs(), TypedWrappers, Exclusions);

        failures.Should().BeEmpty();
    }

    [Fact]
    public void Every_typed_wrapper_names_a_member_that_exists()
    {
        var missing = TypedWrappers
            .Where(wrapper => !WrapperMemberExists(wrapper.Value))
            .Select(wrapper => $"{wrapper.Key} -> {wrapper.Value}")
            .ToList();

        missing.Should().BeEmpty(
            "TypedWrappers names the interface member that wraps each RPC, and a rename or removal of that "
            + "member leaves the table claiming a wrapper that no longer exists. Point the entry at the new "
            + "member, or move the RPC to Exclusions if its wrapper was deliberately removed");
    }

    [Fact]
    public void Exclusions_carry_a_reason_and_a_ruling()
    {
        var incomplete = Exclusions
            .Where(exclusion => string.IsNullOrWhiteSpace(exclusion.Value.Reason) || string.IsNullOrWhiteSpace(exclusion.Value.Ruling))
            .Select(exclusion => exclusion.Key)
            .ToList();

        incomplete.Should().BeEmpty(
            "an exclusion without both a Reason and a Ruling is an RPC dropped from the coverage claim without "
            + "an owner decision to point at");
    }

    [Fact]
    public void Descriptors_enumerate_nineteen_services_and_sixty_five_rpcs()
    {
        GeneratedServices().Should().HaveCount(19);
        GeneratedRpcs().Should().HaveCount(65);
    }

    [Fact]
    public void Sixty_two_rpcs_are_typed_three_are_raw_only_and_none_is_pending()
    {
        TypedWrappers.Should().HaveCount(62);
        Exclusions.Values.Count(exclusion => exclusion.Kind == ExclusionKind.RawOnly).Should().Be(3);
        Exclusions.Values.Count(exclusion => exclusion.Kind == ExclusionKind.Pending).Should().Be(0);
    }

    [Fact]
    public void The_grpc_client_readme_states_the_typed_and_total_rpc_counts()
    {
        var sentence = GrpcReadmeCoverage.Match(ReadmeText("Canton.Ledger.Grpc.Client.README.md"));

        sentence.Success.Should().BeTrue(
            "src/Canton.Ledger.Grpc.Client/README.md no longer contains a sentence of the form "
            + "'The typed clients cover N of the M RPCs'; restore it or update GrpcReadmeCoverage");
        sentence.Groups["typed"].Value.Should().Be("62");
        sentence.Groups["total"].Value.Should().Be("65");
    }

    [Fact]
    public void The_rest_readme_states_the_total_rpc_and_service_counts()
    {
        var sentence = RestReadmeCoverage.Match(ReadmeText("Canton.Ledger.Rest.README.md"));

        sentence.Success.Should().BeTrue(
            "src/Canton.Ledger.Rest/README.md no longer contains a sentence of the form "
            + "'N of the M RPCs in the pinned protos, spread over S service protos'; restore it or update RestReadmeCoverage");
        sentence.Groups["total"].Value.Should().Be("65");
        sentence.Groups["services"].Value.Should().Be("19");
    }

    [Fact]
    public void An_rpc_with_no_wrapper_and_no_exclusion_is_reported_with_both_remedies()
    {
        var hostedParties = Rpc("com.daml.ledger.api.v2", "StateService", "GetHostedParties");

        var failures = AccountingFailures([hostedParties], new SortedDictionary<string, string>(), new SortedDictionary<string, RpcExclusion>());

        failures.Should().ContainSingle().Which.Should()
            .Contain("com.daml.ledger.api.v2.StateService/GetHostedParties")
            .And.Contain("add it to TypedWrappers")
            .And.Contain("add it to Exclusions");
    }

    [Fact]
    public void A_wrapper_for_an_rpc_the_protos_no_longer_declare_is_reported()
    {
        var typed = new SortedDictionary<string, string>
        {
            ["com.daml.ledger.api.v2.StateService/GetLedgerEnd"] = "ICantonLedgerClient.GetLedgerEndAsync",
        };

        var failures = AccountingFailures([], typed, new SortedDictionary<string, RpcExclusion>());

        failures.Should().ContainSingle().Which.Should()
            .Contain("com.daml.ledger.api.v2.StateService/GetLedgerEnd")
            .And.Contain("no longer declares");
    }

    [Fact]
    public void An_rpc_that_is_both_wrapped_and_excluded_is_reported()
    {
        var getLedgerEnd = Rpc("com.daml.ledger.api.v2", "StateService", "GetLedgerEnd");
        var typed = new SortedDictionary<string, string> { [getLedgerEnd.FullName] = "ICantonLedgerClient.GetLedgerEndAsync" };
        var excluded = new SortedDictionary<string, RpcExclusion> { [getLedgerEnd.FullName] = new(ExclusionKind.RawOnly, "r", "r") };

        var failures = AccountingFailures([getLedgerEnd], typed, excluded);

        failures.Should().ContainSingle().Which.Should().Contain("both");
    }

    private static List<string> AccountingFailures(
        IReadOnlyCollection<RpcId> rpcs,
        IReadOnlyDictionary<string, string> typed,
        IReadOnlyDictionary<string, RpcExclusion> excluded)
    {
        var declared = rpcs.Select(rpc => rpc.FullName).ToHashSet(StringComparer.Ordinal);
        var failures = new List<string>();

        failures.AddRange(rpcs
            .Where(rpc => typed.ContainsKey(rpc.FullName) && excluded.ContainsKey(rpc.FullName))
            .Select(rpc => $"{rpc.FullName} is both wrapped in TypedWrappers and listed in Exclusions; keep one"));

        failures.AddRange(rpcs
            .Where(rpc => !typed.ContainsKey(rpc.FullName) && !excluded.ContainsKey(rpc.FullName))
            .Select(rpc => $"{rpc.FullName} has no typed wrapper and no recorded exclusion. "
                + "Either wrap it (a member on ICantonLedgerClient or IAdminClient, implemented by the gRPC client, "
                + "the REST client and the fake) and add it to TypedWrappers, or, if it stays raw-only or its wrapper "
                + "is tracked as pending, add it to Exclusions with a Reason and a Ruling a public reader can open. "
                + "Then update the counts pinned in this class and in the two READMEs they are checked against"));

        failures.AddRange(typed.Keys.Concat(excluded.Keys)
            .Where(name => !declared.Contains(name))
            .Select(name => $"{name} is named in TypedWrappers or Exclusions but the vendored protos no longer declares it; delete the entry"));

        return failures;
    }

    private static bool WrapperMemberExists(string wrapper)
    {
        var separator = wrapper.IndexOf('.', StringComparison.Ordinal);
        var wrapperType = WrapperInterfaces[wrapper[..separator]];
        var memberName = wrapper[(separator + 1)..];

        return wrapperType.GetInterfaces().Prepend(wrapperType)
            .SelectMany(candidate => candidate.GetMethods())
            .Any(method => method.Name == memberName);
    }

    private static IReadOnlyCollection<RpcId> GeneratedRpcs() =>
        GeneratedServices()
            .SelectMany(service => service.Methods.Select(method => new RpcId($"{service.FullName}/{method.Name}")))
            .ToList();

    private static IReadOnlyCollection<ServiceDescriptor> GeneratedServices()
    {
        var generatedAssembly = typeof(Com.Daml.Ledger.Api.V2.StateService).Assembly;
        var services = generatedAssembly.GetTypes()
            .Where(candidate => candidate.GetNestedTypes().Any(nested => nested.Name == candidate.Name + "Client"))
            .Select(candidate => candidate.GetProperty("Descriptor", BindingFlags.Public | BindingFlags.Static))
            .Where(property => property?.PropertyType == typeof(ServiceDescriptor))
            .Select(property => (ServiceDescriptor)property!.GetValue(null)!)
            .ToList();

        if (services.Count == 0)
        {
            throw new InvalidOperationException(
                $"No service descriptors were found in {generatedAssembly.GetName().Name}; this guard would otherwise pass vacuously.");
        }

        return services;
    }

    private static RpcId Rpc(string package, string service, string method) => new($"{package}.{service}/{method}");

    private static string ReadmeText(string fileName) =>
        Regex.Replace(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, ReadmeDirectory, fileName)), @"\s+", " ");

    private sealed record RpcId(string FullName);

    private enum ExclusionKind
    {
        RawOnly,
        Pending,
    }

    private sealed record RpcExclusion(ExclusionKind Kind, string Reason, string Ruling);
}
