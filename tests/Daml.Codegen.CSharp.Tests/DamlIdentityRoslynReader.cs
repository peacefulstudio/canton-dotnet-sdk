// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using Daml.Codegen.CSharp.CodeGen;
using Daml.Testing.Roslyn;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Daml.Codegen.CSharp.Tests;

internal sealed record DamlEntityIdentity(string PackageId, string ModuleName, string EntityName);

internal sealed record DamlPackageIdentity(string PackageId, string PackageName, string PackageVersion);

/// <summary>
/// Reads the Daml identity of generated types the way a consumer's Roslyn tooling does: from the
/// attribute arguments of a compilation, once over the emitted source and once over the compiled
/// assembly the source produced.
/// </summary>
internal sealed class DamlIdentityRoslynReader
{
    private readonly CSharpCompilation _compilation;

    private DamlIdentityRoslynReader(CSharpCompilation compilation) => _compilation = compilation;

    internal static DamlIdentityRoslynReader FromSource(IReadOnlyList<GeneratedFile> files) =>
        new(EmittedCodeCompilesTestHelpers.CompileEmittedFilesToCompilation(files, DocumentationMode.Parse));

    internal static DamlIdentityRoslynReader FromCompiledAssembly(IReadOnlyList<GeneratedFile> files)
    {
        var source = EmittedCodeCompilesTestHelpers.CompileEmittedFilesToCompilation(files, DocumentationMode.Parse);
        using var stream = new MemoryStream();
        var emit = source.Emit(stream);
        if (!emit.Success)
        {
            throw new InvalidOperationException(
                "The emitted sources must compile: "
                + string.Join("\n", emit.Diagnostics
                    .Where(d => d.Severity == DiagnosticSeverity.Error)
                    .Select(d => d.GetMessage(CultureInfo.InvariantCulture))));
        }

        var consumer = CSharpCompilation.Create(
            "IdentityConsumer",
            references: [.. ConsumerReferenceSet.Assemblies, MetadataReference.CreateFromImage(stream.ToArray())],
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithMetadataImportOptions(MetadataImportOptions.All));
        return new DamlIdentityRoslynReader(consumer);
    }

    internal static DamlIdentityRoslynReader Over(string origin, IReadOnlyList<GeneratedFile> files) =>
        origin == "source" ? FromSource(files) : FromCompiledAssembly(files);

    internal IReadOnlyDictionary<string, DamlEntityIdentity> EntitiesByTypeName() =>
        AllTypes(EmittedAssembly().GlobalNamespace)
            .Select(type => (Type: type, Attribute: type.GetAttributes().SingleOrDefault(IsNamed("DamlEntityAttribute"))))
            .Where(entry => entry.Attribute is not null)
            .ToDictionary(
                entry => entry.Type.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
                entry => new DamlEntityIdentity(Text(entry.Attribute!, 0), Text(entry.Attribute!, 1), Text(entry.Attribute!, 2)));

    internal IReadOnlyList<DamlPackageIdentity> Packages() =>
        EmittedAssembly().GetAttributes()
            .Where(IsNamed("DamlPackageAttribute"))
            .Select(attribute => new DamlPackageIdentity(Text(attribute, 0), Text(attribute, 1), Text(attribute, 2)))
            .ToList();

    internal IReadOnlyDictionary<string, string> PackageIdConstantsByClassName() =>
        AllTypes(EmittedAssembly().GlobalNamespace)
            .Where(type => type.Name.StartsWith("DamlPackage", StringComparison.Ordinal))
            .Select(type => (Type: type, Id: type.GetMembers("Id").OfType<IFieldSymbol>().SingleOrDefault(field => field.IsConst)))
            .Where(entry => entry.Id is not null)
            .ToDictionary(
                entry => entry.Type.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat),
                entry => (string)entry.Id!.ConstantValue!);

    private IAssemblySymbol EmittedAssembly() =>
        _compilation.SourceModule.ReferencedAssemblySymbols
            .FirstOrDefault(assembly => assembly.Name == "EmittedCodeCompilesTests-emit")
        ?? _compilation.Assembly;

    private static Func<AttributeData, bool> IsNamed(string name) =>
        attribute => attribute.AttributeClass?.Name == name;

    private static string Text(AttributeData attribute, int index) =>
        (string)attribute.ConstructorArguments[index].Value!;

    private static IEnumerable<INamedTypeSymbol> AllTypes(INamespaceSymbol ns) =>
        ns.GetTypeMembers().SelectMany(WithNested)
            .Concat(ns.GetNamespaceMembers().SelectMany(AllTypes));

    private static IEnumerable<INamedTypeSymbol> WithNested(INamedTypeSymbol type) =>
        type.GetTypeMembers().SelectMany(WithNested).Prepend(type);
}
