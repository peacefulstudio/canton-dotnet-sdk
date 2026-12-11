// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Daml.Codegen.CSharp.CodeGen;

internal static class SubmissionParameters
{
    internal static void WriteExerciseDocs(IndentWriter indent) =>
        WriteDocs(indent, "a per-choice default would bucket every submission of the same choice under one ID");

    internal static void WriteCreateDocs(IndentWriter indent) =>
        WriteDocs(indent, "a per-template default would bucket every create of the same template under one ID");

    private static void WriteDocs(IndentWriter indent, string whyNoDefaultWorkflowId)
    {
        indent.AppendLine($"/// <param name=\"workflowId\">Optional workflow id; passed through to the ledger when supplied. No default — workflow IDs are correlation keys, and {whyNoDefaultWorkflowId}.</param>");
        indent.AppendLine("/// <param name=\"commandId\">Optional command id for deduplication; a fresh id is minted only when omitted. The id the submission was sent with, minted or supplied, is reported on the outcome's <c>CommandId</c>, including a failed one; look it up on the completion stream to learn whether the submission was accepted before deciding to retry.</param>");
        indent.AppendLine("/// <param name=\"timeout\">Optional per-attempt deadline, applied best-effort by the transport; transports without a server-side deadline apply a client-side bound only. The default <c>null</c> falls back to the client-wide <c>Timeout</c> option (30 seconds unless changed). An overrun surfaces as an <c>InfraError</c> outcome.</param>");
        indent.AppendLine("/// <param name=\"configure\">Optional hook that receives the submission built for this call and returns the one to submit, so a caller can add what this helper does not expose: <c>s => s.WithDisclosedContracts(holding.Disclosure!)</c>, <c>WithDeduplicationPeriod</c>, <c>WithSynchronizerId</c> or <c>WithMinLedgerTime</c>. It runs after <c>workflowId</c> and <c>commandId</c> are applied. It must keep the helper's command, and the submitter's act-as and read-as parties replace any set on the submission. The default <c>null</c> submits the submission unchanged.</param>");
        indent.AppendLine("/// <param name=\"cancellationToken\">Cancellation token.</param>");
    }

    internal static void WriteAndCloseSignature(IndentWriter indent, CodeGenOptions options)
    {
        indent.AppendLine($"{options.NullableReference("string")} workflowId = null,");
        indent.AppendLine($"{TypeReferenceQualifier.Qualify(RuntimeTypeNames.CommandId)}? commandId = null,");
        indent.AppendLine("global::System.TimeSpan? timeout = null,");
        indent.AppendLine($"{options.NullableReference(ConfigureParameterType())} configure = null,");
        indent.AppendLine("global::System.Threading.CancellationToken cancellationToken = default)");
    }

    private static string ConfigureParameterType()
    {
        var submission = TypeReferenceQualifier.Qualify(RuntimeTypeNames.CommandsSubmission);
        return $"{TypeReferenceQualifier.Qualify("Func")}<{submission}, {submission}>";
    }
}
