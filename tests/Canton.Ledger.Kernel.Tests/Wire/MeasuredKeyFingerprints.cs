// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Canton.Ledger.Kernel.Tests.Wire;

/// <summary>
/// Public keys, sent as X.509 SubjectPublicKeyInfo, whose fingerprints a Canton 3.8.1 participant
/// (Splice 0.11.0 LocalNet) returned from <c>GenerateExternalPartyTopology</c>.
/// </summary>
internal static class MeasuredKeyFingerprints
{
    internal const string MlDsa65SubjectPublicKeyInfoBase64 =
        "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";

    internal const string P384SubjectPublicKeyInfoHex =
        "3076301006072a8648ce3d020106052b8104002203620004ebba0f8fa0b4d036b3667c876b05393aeb9a3c3661cbc505305e2321a3f818fed927a634e27ca3a991ffbce39861fff023e33d73a2f4dcf8c77aaa4cc8b135440cfcf3b807ba79418060b9fce3b9e587b844e77a1008b4acd7b0fc94c4b1476d";
}
