// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Codegen.Intermediate.Model;

namespace Daml.Codegen.CSharp.CodeGen;

internal sealed partial class PackageNameTable
{
    private const string DamlPackageClassBaseName = "DamlPackage";

    private IReadOnlyDictionary<string, string> _damlPackageClassNames = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// The namespace of the file that carries the assembly attributes of a package that emits an
    /// attributed type: the registration class's namespace when the package registers anything,
    /// otherwise the namespace of the first module, by ordinal name, that emits an attributed type;
    /// <c>null</c> when the package emits none, so the file goes to its first module that emits a
    /// file, or when its types take their identity from <see cref="CodeGenOptions.EntityOrigins"/>.
    /// </summary>
    internal string? PackageIdentityNamespace { get; private set; }

    /// <summary>
    /// The name of the internal class that holds the package id for <paramref name="moduleName"/>,
    /// emitted in the module's own namespace, or <c>null</c> when the module emits no attributed
    /// type. It is <c>DamlPackage</c> in every module, gaining trailing <c>_</c>s until it clashes
    /// with no top-level type, interface marker or registration class of the module and no first
    /// segment of a namespace beneath the module's own.
    /// </summary>
    internal string? DamlPackageClassName(string moduleName) =>
        _damlPackageClassNames.GetValueOrDefault(moduleName);

    private void AssignPackageIdentity(
        CodeGenOptions options,
        TypeRootFilter rootFilter,
        IReadOnlyDictionary<string, IReadOnlySet<string>> reservedByModule)
    {
        if (options.EntityOrigins is not null)
        {
            return;
        }

        var classNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var module in _package.Modules.Where(module => EmitsAttributedTypes(module, rootFilter)))
        {
            var moduleNamespace = ModuleNamespaces[module.Name];
            var taken = new HashSet<string>(reservedByModule[module.Name], StringComparer.Ordinal);
            taken.UnionWith(module.Interfaces.Select(iface => InterfaceMarkerName(module.Name, iface.Name)));
            if (Registration is { } registration && registration.Namespace == moduleNamespace)
            {
                taken.Add(registration.ClassName);
            }
            taken.UnionWith(ChildNamespaceSegments(moduleNamespace));

            var className = DamlPackageClassBaseName;
            while (taken.Contains(className))
            {
                className += RenameSuffix;
            }
            classNames[module.Name] = className;
        }

        _damlPackageClassNames = classNames;
        PackageIdentityNamespace = Registration?.Namespace
            ?? classNames.Keys.Order(StringComparer.Ordinal).Select(module => ModuleNamespaces[module]).FirstOrDefault();
    }

    private bool EmitsAttributedTypes(DamlModule module, TypeRootFilter rootFilter)
    {
        var interfaceNames = module.Interfaces.Select(iface => iface.Name).ToHashSet(StringComparer.Ordinal);
        var templateNames = module.Templates.Select(template => template.Name).ToHashSet(StringComparer.Ordinal);
        return module.Templates.Any(template => rootFilter.Includes(module.Name, template.Name))
            || module.Interfaces.Any(iface => rootFilter.Includes(module.Name, iface.Name))
            || module.DataTypes.Any(dataType =>
                !templateNames.Contains(dataType.Name)
                && !interfaceNames.Contains(dataType.Name)
                && NestedChoiceArgumentHome(module.Name, dataType.Name) is null);
    }

    private IEnumerable<string> ChildNamespaceSegments(string moduleNamespace)
    {
        var childNamespacePrefix = moduleNamespace + ".";
        return ModuleNamespaces.Values
            .Where(candidate => candidate.StartsWith(childNamespacePrefix, StringComparison.Ordinal))
            .Select(candidate => candidate[childNamespacePrefix.Length..].Split('.')[0]);
    }
}
