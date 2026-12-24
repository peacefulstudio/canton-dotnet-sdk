// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Canton.Ledger.Testing;

/// <summary>
/// One call a test made on <see cref="FakeLedgerClient"/> or <see cref="FakeAdminClient"/>, as handed to
/// the delegate staged through <see cref="FakeLedgerClientBuilder.WithThrowingCallFailure(Func{FakeCall, Exception}, bool)"/>
/// or <see cref="FakeAdminClientBuilder.WithThrowingCallFailure(Func{FakeCall, Exception})"/>, which decides
/// whether that call fails.
/// </summary>
public sealed class FakeCall
{
    internal FakeCall(string member, int callNumber, IReadOnlyList<object?> arguments)
    {
        Member = member;
        CallNumber = callNumber;
        Arguments = arguments;
    }

    /// <summary>
    /// The name of the interface member called, as <c>nameof</c> spells it: for example
    /// <c>nameof(IAdminClient.DeleteUserAsync)</c>. Overloads and generic instantiations of one member
    /// share its name.
    /// </summary>
    public string Member { get; }

    /// <summary>
    /// How many calls of <see cref="Member"/> the client has seen, this one included: <c>1</c> for the
    /// first. Each member name has its own count, so calls of other members never move it.
    /// </summary>
    public int CallNumber { get; }

    /// <summary>
    /// The arguments of the call in declaration order, without the cancellation token. An optional
    /// argument the caller left out appears as its default value.
    /// </summary>
    public IReadOnlyList<object?> Arguments { get; }
}
