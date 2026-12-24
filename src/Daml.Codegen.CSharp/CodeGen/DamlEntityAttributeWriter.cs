// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Daml.Codegen.CSharp.CodeGen;

/// <summary>
/// Writes the <c>DamlEntity</c> attribute every generated type that stands for a Daml type carries,
/// the one writer all type emitters call, outside every documentation condition. The package id
/// reaches the attribute through <see cref="DamlPackageConstant.ReferenceFrom"/>, the reference
/// a template's <c>TemplateId</c> and <c>PackageId</c> and an interface's <c>InterfaceId</c>,
/// <c>PackageId</c> and <c>DamlTypeId</c> use too, so no type file carries its own package id;
/// the types the runtime's stdlib bindings are emitted for state their real package as a literal
/// instead.
/// </summary>
internal static class DamlEntityAttributeWriter
{
    /// <summary>
    /// Writes the attribute line for the Daml type <paramref name="entityName"/> of
    /// <paramref name="moduleName"/> into <paramref name="indent"/>.
    /// </summary>
    /// <param name="indent">Where the attribute goes, directly above the type declaration.</param>
    /// <param name="context">The module whose namespace the type is emitted into.</param>
    /// <param name="options">Read for <see cref="CodeGenOptions.EntityOrigins"/>.</param>
    /// <param name="moduleName">The declaring Daml module, in the Daml-LF spelling.</param>
    /// <param name="entityName">The Daml type name, in the Daml-LF spelling.</param>
    internal static void Write(IndentWriter indent, PackageEmitContext context, CodeGenOptions options, string moduleName, string entityName)
    {
        var (packageId, module, entity) = options.EntityOrigins is { } origins
            ? OriginOf(origins, moduleName, entityName)
            : (DamlPackageConstant.ReferenceFrom(context), moduleName, entityName);

        indent.AppendLine(
            $"[{TypeReferenceQualifier.Qualify(RuntimeTypeNames.DamlEntityAttribute)}" +
            $"({packageId}, {ConstantsEmitter.TextLiteral(module)}, {ConstantsEmitter.TextLiteral(entity)})]");
    }

    private static (string PackageId, string Module, string Entity) OriginOf(
        IReadOnlyDictionary<string, DamlEntityOrigin> origins, string moduleName, string entityName) =>
        origins.TryGetValue($"{moduleName}:{entityName}", out var origin)
            ? (ConstantsEmitter.TextLiteral(origin.PackageId), origin.ModuleName, origin.EntityName)
            : throw new CodegenException(
                $"No Daml identity is recorded for the generated type '{moduleName}:{entityName}'. " +
                "A type emitted with explicit origins must have one: falling back to the emitted package would state a false identity.");
}
