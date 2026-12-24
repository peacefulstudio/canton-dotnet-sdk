// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Daml.Runtime.Streams;

internal static class UnclassifiedRawKind
{
    internal const string EventSubject = "event";

    internal const string SnapshotRowSubject = "snapshot row";

    internal static string? Validated(
        UnclassifiedKind kind,
        string? rawKind,
        string subject,
        string kindParameterName,
        string rawKindParameterName) =>
        (kind, rawKind) switch
        {
            _ when !Enum.IsDefined(kind) => throw new ArgumentException(
                $"An Unclassified {subject} must carry a defined UnclassifiedKind; {(int)kind} is not one.",
                kindParameterName),
            (UnclassifiedKind.Unknown, null) => throw new ArgumentException(
                $"An Unclassified {subject} with Kind Unknown must carry the transport's raw descriptor in RawKind.",
                rawKindParameterName),
            (UnclassifiedKind.Unknown, var blank) when string.IsNullOrWhiteSpace(blank) => throw new ArgumentException(
                $"An Unclassified {subject} with Kind Unknown must carry the transport's raw descriptor in RawKind; a blank one names nothing.",
                rawKindParameterName),
            (not UnclassifiedKind.Unknown, not null) => throw new ArgumentException(
                $"An Unclassified {subject} with the enumerated Kind '{kind}' must not carry a RawKind; RawKind is populated only for Unknown.",
                rawKindParameterName),
            _ => rawKind,
        };
}
