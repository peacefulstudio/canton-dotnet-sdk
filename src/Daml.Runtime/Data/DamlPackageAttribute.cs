// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Daml.Runtime.Data;

/// <summary>
/// States which Daml package an assembly of generated bindings was generated from. Emitted by
/// canton-dotnet-sdk once per package, so an assembly that compiles the bindings of several
/// packages carries one attribute for each.
/// </summary>
[System.AttributeUsage(System.AttributeTargets.Assembly, AllowMultiple = true, Inherited = false)]
public sealed class DamlPackageAttribute : System.Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DamlPackageAttribute"/> class.
    /// </summary>
    /// <param name="packageId">The id of the Daml package.</param>
    /// <param name="packageName">The name of the Daml package.</param>
    /// <param name="packageVersion">The version of the Daml package, exactly as its DAR spells it.</param>
    public DamlPackageAttribute(string packageId, string packageName, string packageVersion)
    {
        PackageId = packageId;
        PackageName = packageName;
        PackageVersion = packageVersion;
    }

    /// <summary>
    /// Gets the id of the Daml package.
    /// </summary>
    public string PackageId { get; }

    /// <summary>
    /// Gets the name of the Daml package.
    /// </summary>
    public string PackageName { get; }

    /// <summary>
    /// Gets the version of the Daml package, exactly as its DAR spells it.
    /// </summary>
    public string PackageVersion { get; }
}
