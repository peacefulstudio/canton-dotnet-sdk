// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Security.Cryptography;
using Canton.Ledger.Abstractions;
using Canton.Ledger.Kernel.Wire;
using Canton.Ledger.Testing.Helpers;
using Daml.Runtime.Data;
using PreparedTransaction = Com.Daml.Ledger.Api.V2.Interactive.PreparedTransaction;

namespace Canton.Ledger.Client.Parity.Tests;

/// <summary>The onboarding and hashing steps the external-signing parity suites share.</summary>
internal static class ExternalSigningSteps
{
    internal static Task<(ExternalPartyTopology Generated, Party Allocated)> OnboardAsync(
        ExternalSigningCapability capability,
        ExternalSigningScenario scenario,
        ECDsa key,
        CancellationToken cancellationToken) =>
        ExternalSigningFlow.OnboardAsync(
            capability.Admin, capability.Client, scenario.PartyHint, key, cancellationToken);

    internal static string RecomputedHashHex(PreparedSubmission prepared) =>
        Convert.ToHexStringLower(PreparedTransactionHasher.Hash(
            PreparedTransaction.Parser.ParseFrom(prepared.PreparedTransaction.Span), prepared.HashingSchemeVersion));
}
