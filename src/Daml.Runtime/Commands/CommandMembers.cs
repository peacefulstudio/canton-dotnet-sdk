// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Runtime.Data;

namespace Daml.Runtime.Commands;

internal static class CommandMembers
{
    internal static T Required<T>(T? value, string parameterName)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(value, parameterName);
        return value;
    }

    internal static ChoiceName Required(ChoiceName choice, string parameterName) =>
        choice == default
            ? throw new ArgumentException("A command must name a choice; got a default (uninitialized) ChoiceName.", parameterName)
            : choice;

    internal static string? AddressablePackageName(string? packageName, string parameterName)
    {
        if (PackageNames.IsPlaceholder(packageName))
        {
            return packageName;
        }

        if (string.IsNullOrWhiteSpace(packageName))
        {
            throw new ArgumentException("A package name must not be whitespace.", parameterName);
        }

        return packageName.StartsWith(PackageNames.ReferencePrefix, StringComparison.Ordinal)
            ? throw new ArgumentException(
                $"Package name '{packageName}' already carries the '#' by-package-name prefix; pass the bare package name.",
                parameterName)
            : packageName;
    }
}
