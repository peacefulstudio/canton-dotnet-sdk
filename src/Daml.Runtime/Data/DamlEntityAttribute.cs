// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Daml.Runtime.Data;

/// <summary>
/// States which Daml type a generated C# type stands for, so tooling that reads the bindings
/// (a Roslyn analyzer, an IDE extension) finds the Daml type without re-implementing the
/// generator's naming rules. Emitted by canton-dotnet-sdk on every generated template,
/// interface, record, variant and enum. Module and entity names are spelled as Daml-LF spells
/// them, with damlc's escaping of special characters kept
/// (<c>Asset$u0027</c> for <c>Asset'</c>).
/// </summary>
[System.AttributeUsage(System.AttributeTargets.Class | System.AttributeTargets.Interface | System.AttributeTargets.Enum, AllowMultiple = false, Inherited = false)]
public sealed class DamlEntityAttribute : System.Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DamlEntityAttribute"/> class.
    /// </summary>
    /// <param name="packageId">The id of the Daml package declaring the type.</param>
    /// <param name="moduleName">The Daml module declaring the type, in the Daml-LF spelling.</param>
    /// <param name="entityName">The Daml type name, in the Daml-LF spelling.</param>
    public DamlEntityAttribute(string packageId, string moduleName, string entityName)
    {
        PackageId = packageId;
        ModuleName = moduleName;
        EntityName = entityName;
    }

    /// <summary>
    /// Gets the id of the Daml package declaring the type.
    /// </summary>
    public string PackageId { get; }

    /// <summary>
    /// Gets the Daml module declaring the type, in the Daml-LF spelling.
    /// </summary>
    public string ModuleName { get; }

    /// <summary>
    /// Gets the Daml type name, in the Daml-LF spelling.
    /// </summary>
    public string EntityName { get; }
}
