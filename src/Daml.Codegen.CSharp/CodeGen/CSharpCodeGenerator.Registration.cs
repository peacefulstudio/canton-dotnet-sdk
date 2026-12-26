// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Codegen.Intermediate.Model;
using Daml.Runtime.Serialization;
using RuntimeNamespaces = Daml.Runtime.RuntimeNamespaces;

namespace Daml.Codegen.CSharp.CodeGen;

public sealed partial class CSharpCodeGenerator
{
    private const string ModuleInitializerAttribute = "global::System.Runtime.CompilerServices.ModuleInitializer";

    private const string RegistryType = $"global::{RuntimeNamespaces.Serialization}.{nameof(GeneratedTypeReaders)}";

    private const string RegisterMethodName = "Register";

    private const string RuntimeFloorAttribute =
        $"global::System.Reflection.AssemblyMetadata(\"{RuntimeCompatibility.AssemblyMetadataKey}\", \"{RuntimeCompatibility.MinimumRuntimeVersion}\")";

    private const string RegistrationFileBaseName = "PackageRegistration";

    private const string DamlPackageFileBaseName = "DamlPackage";

    private sealed record EmittedRegistrationFile(string PackageName, string ModuleName, EmittedDeclarationFile Declaration);

    private EmittedRegistrationFile? GenerateRegistration(
        DarCrossPackageResolver resolver,
        IReadOnlyList<PackageEmitContext> moduleContexts,
        IReadOnlyList<PackageEmitContext> emittingModules,
        IReadOnlySet<string> packageFilePaths)
    {
        if (options.EntityOrigins is not null || emittingModules.Count == 0)
        {
            return null;
        }

        var nameTable = emittingModules[0].NameTable;
        var homeModule = nameTable.PackageIdentityNamespace is { } typedHomeNamespace
            ? moduleContexts.First(candidate => candidate.Namespace == typedHomeNamespace)
            : emittingModules.MinBy(candidate => candidate.Module.Name, StringComparer.Ordinal)!;
        var identityNamespace = homeModule.Namespace;
        var assemblyAttributes = new[] { RuntimeFloorAttribute, DamlPackageAttributeOf(homeModule.Package) };

        var code = nameTable.Registration is { } registration
            ? EmitFile(identityNamespace, assemblyAttributes, indent => WriteRegistrationClass(indent, registration, RegistrationCallsOf(resolver, moduleContexts, nameTable, registration)))
            : EmitAssemblyAttributesFile(assemblyAttributes);

        var path = FreeFilePath(identityNamespace, RegistrationFileBaseName, packageFilePaths);
        return new EmittedRegistrationFile(
            homeModule.Package.Name,
            homeModule.Module.Name,
            new EmittedDeclarationFile("package registration", RegistrationFileBaseName, GeneratedFile.Text(path, code)));
    }

    private static string DamlPackageAttributeOf(DamlPackage package) =>
        $"{TypeReferenceQualifier.Qualify(RuntimeTypeNames.DamlPackageAttribute)}" +
        $"({ConstantsEmitter.TextLiteral(package.PackageId)}, {ConstantsEmitter.TextLiteral(package.Name)}, {ConstantsEmitter.TextLiteral(OriginalVersionOf(package))})";

    private static string OriginalVersionOf(DamlPackage package) =>
        package.RawVersion ?? $"{package.Version.Major}.{package.Version.Minor}.{Math.Max(package.Version.Build, 0)}";

    private static void WriteRegistrationClass(IndentWriter indent, PackageRegistration registration, IReadOnlyList<string> calls)
    {
        indent.AppendLine($"internal static class {registration.ClassName}");
        indent.AppendLine("{");
        indent.Indent();
        indent.AppendLine($"[{ModuleInitializerAttribute}]");
        indent.AppendLine($"internal static void {RegisterMethodName}()");
        indent.AppendLine("{");
        indent.Indent();
        foreach (var call in calls)
        {
            indent.AppendLine(call);
        }
        indent.Dedent();
        indent.AppendLine("}");
        indent.Dedent();
        indent.AppendLine("}");
    }

    private IReadOnlyList<string> RegistrationCallsOf(
        DarCrossPackageResolver resolver,
        IReadOnlyList<PackageEmitContext> moduleContexts,
        PackageNameTable nameTable,
        PackageRegistration registration)
    {
        var calls = new List<string>();
        foreach (var template in registration.Templates)
        {
            var context = moduleContexts.Single(candidate => candidate.Module.Name == template.Module.Name);
            calls.AddRange(RegistrationCallsOf(template, context, new DamlTypeMapper(context, resolver, options)));
        }
        foreach (var iface in registration.Interfaces)
        {
            var marker = QualifiedName(nameTable, iface.Module.Name, nameTable.InterfaceMarkerName(iface.Module.Name, iface.Interface.Name));
            calls.Add(RegistrationCall("ForChoices", marker));
        }
        return calls;
    }

    private static string FreeFilePath(string moduleNamespace, string baseFileName, IReadOnlySet<string> takenPaths)
    {
        var fileBaseName = baseFileName;
        while (takenPaths.Contains(RelativeFilePath(moduleNamespace, $"{fileBaseName}.cs")))
        {
            fileBaseName += "_";
        }
        return RelativeFilePath(moduleNamespace, $"{fileBaseName}.cs");
    }

    private static IEnumerable<string> RegistrationCallsOf(
        RegisteredTemplate template,
        PackageEmitContext context,
        DamlTypeMapper mapper)
    {
        var templateType = QualifiedName(
            context.NameTable,
            template.Module.Name,
            context.EmittedTypeName(template.Module.Name, template.Template.Name));

        yield return RegistrationCall("ForRecord", templateType);
        yield return RegistrationCall("ForChoices", templateType);
        if (template.Template.Key is { } keyType)
        {
            yield return RegistrationCall("ForKey", templateType, mapper.MapType(keyType));
        }
    }

    private static string RegistrationCall(string method, params string[] typeArguments) =>
        $"{RegistryType}.{method}<{string.Join(", ", typeArguments)}>();";

    private static string QualifiedName(PackageNameTable nameTable, string moduleName, string typeName) =>
        Identifiers.GlobalQualified(nameTable.ModuleNamespaces[moduleName], typeName);
}
