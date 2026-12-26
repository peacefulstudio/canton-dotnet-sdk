// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Daml.Codegen.CSharp.CodeGen;

/// <summary>
/// The <c>Id</c> constant of the internal <c>DamlPackage</c> class each module that emits a Daml
/// type carries in its own namespace: the one place a generated file writes the package id of
/// its own package. Every other generated reference to that id goes through
/// <see cref="ReferenceFrom"/>, so a new package id rewrites only the class's file and the
/// registration file.
/// </summary>
internal static class DamlPackageConstant
{
    /// <summary>The name of the constant inside the <c>DamlPackage</c> class.</summary>
    internal const string MemberName = "Id";

    /// <summary>
    /// The fully qualified C# expression that reads the package id from the <c>DamlPackage</c>
    /// class of <paramref name="context"/>'s module, under the name that class was given.
    /// </summary>
    /// <param name="context">The module whose namespace the referring type is emitted into.</param>
    /// <exception cref="CodegenException">The module was named no <c>DamlPackage</c> class.</exception>
    internal static string ReferenceFrom(PackageEmitContext context) =>
        Identifiers.GlobalQualified(
            context.Namespace,
            $"{context.NameTable.DamlPackageClassName(context.Module.Name) ?? throw MissingHolder(context)}.{MemberName}");

    private static CodegenException MissingHolder(PackageEmitContext context) =>
        new($"Module '{context.Module.Name}' of package '{context.Package.Name}' emits a Daml type but no DamlPackage class was named for it.");
}
