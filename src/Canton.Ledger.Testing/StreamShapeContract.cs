// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Runtime;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Streams;

namespace Canton.Ledger.Testing;

internal static class StreamShapeContract
{
    internal static ContractStreamEvent<T>[] AcsDelta<T>(ContractStreamEvent<T>[] events, string parameterName)
        where T : ITemplate, IDamlRecord<T> =>
        Without(
            events,
            streamEvent => streamEvent is ContractStreamEvent<T>.Exercised,
            $"WithContractEvents<{typeof(T).Name}>",
            "Exercised",
            "an archival is an Archived event",
            $"WithLedgerEffects<{typeof(T).Name}>",
            parameterName);

    internal static ContractStreamEvent<T>[] LedgerEffects<T>(ContractStreamEvent<T>[] events, string parameterName)
        where T : ITemplate, IDamlRecord<T> =>
        Without(
            events,
            streamEvent => streamEvent is ContractStreamEvent<T>.Archived,
            $"WithLedgerEffects<{typeof(T).Name}>",
            "Archived",
            "a consuming Exercised event is a contract's archival",
            $"WithContractEvents<{typeof(T).Name}>",
            parameterName);

    internal static InterfaceStreamEvent<TInterface, TView>[] AcsDelta<TInterface, TView>(
        InterfaceStreamEvent<TInterface, TView>[] events,
        string parameterName)
        where TInterface : IDamlInterface, IHasView<TView>
        where TView : IDamlRecord<TView> =>
        Without(
            events,
            streamEvent => streamEvent is InterfaceStreamEvent<TInterface, TView>.Exercised,
            $"WithInterfaceEvents<{typeof(TInterface).Name}, {typeof(TView).Name}>",
            "Exercised",
            "an archival is an Archived event",
            $"WithInterfaceLedgerEffects<{typeof(TInterface).Name}, {typeof(TView).Name}>",
            parameterName);

    internal static InterfaceStreamEvent<TInterface, TView>[] LedgerEffects<TInterface, TView>(
        InterfaceStreamEvent<TInterface, TView>[] events,
        string parameterName)
        where TInterface : IDamlInterface, IHasView<TView>
        where TView : IDamlRecord<TView> =>
        Without(
            events,
            streamEvent => streamEvent is InterfaceStreamEvent<TInterface, TView>.Archived,
            $"WithInterfaceLedgerEffects<{typeof(TInterface).Name}, {typeof(TView).Name}>",
            "Archived",
            "a consuming Exercised event is a contract's archival",
            $"WithInterfaceEvents<{typeof(TInterface).Name}, {typeof(TView).Name}>",
            parameterName);

    private static TEvent[] Without<TEvent>(
        TEvent[] events,
        Func<TEvent, bool> isForeignToShape,
        string stagingCall,
        string foreignArm,
        string archivalForm,
        string otherShapeCall,
        string parameterName)
    {
        var staged = events.ToArray();
        var position = Array.FindIndex(staged, streamEvent => isForeignToShape(streamEvent));

        if (position >= 0)
        {
            throw new ArgumentException(
                $"{stagingCall} stages an {foreignArm} event at position {position}, which the stream it replays " +
                $"never emits: on that shape {archivalForm}. A test that passes on it proves nothing about a real " +
                $"participant. Stage the event through {otherShapeCall} instead.",
                parameterName);
        }

        return staged;
    }
}
