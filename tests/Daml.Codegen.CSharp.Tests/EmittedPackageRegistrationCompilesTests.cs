// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using AwesomeAssertions;
using Daml.Codegen.CSharp.CodeGen;
using Daml.Codegen.Intermediate.Model;
using Microsoft.CodeAnalysis;
using Xunit;
using static Daml.Codegen.CSharp.Tests.EmittedCodeCompilesTestHelpers;
using static Daml.Codegen.CSharp.Tests.TestHelpers.GeneratorFactory;

namespace Daml.Codegen.CSharp.Tests;

/// <summary>
/// Pins that the registration files of several packages compile into one assembly. The MSBuild
/// path compiles every generated directory into one consumer assembly, so two packages — two
/// versions of one package included — must never declare the same registration class in one
/// namespace (CS0101), and a registration class must not clash with a type of the package it
/// registers.
/// </summary>
public class EmittedPackageRegistrationCompilesTests
{
    private static DamlChoice Choice(string name) =>
        new()
        {
            Name = name,
            Consuming = false,
            ArgumentType = new DamlPrimitiveType(DamlPrimitive.Unit),
            ReturnType = new DamlPrimitiveType(DamlPrimitive.Unit),
        };

    private static DamlDataType Record(string name) =>
        new()
        {
            Name = name,
            Definition = new DamlRecordDefinition([new DamlFieldDefinition("owner", new DamlPrimitiveType(DamlPrimitive.Party))]),
        };

    private static DamlPackage PackageOf(string packageId, string packageName, params string[] templateNames) =>
        PackageIn("Shared.Module", packageId, packageName, templateNames);

    private static DamlPackage PackageIn(string moduleName, string packageId, string packageName, params string[] templateNames) =>
        new()
        {
            PackageId = packageId,
            Name = packageName,
            Version = new Version(1, 0, 0),
            LfVersion = "2.1",
            Modules =
            [
                new DamlModule
                {
                    Name = moduleName,
                    Templates = templateNames
                        .Select(name => new DamlTemplate { Name = name, Choices = [Choice("Ping")], Key = new DamlPrimitiveType(DamlPrimitive.Text) })
                        .ToList(),
                    DataTypes = templateNames.Select(Record).ToList(),
                    Interfaces = [new DamlInterface { Name = $"I{templateNames[0]}Facade", Choices = [Choice("Look")] }],
                },
            ],
        };

    private static IReadOnlyList<GeneratedFile> GenerateAlone(DamlPackage package) =>
        CreateGenerator().Generate(new DarModel { MainPackage = package, Dependencies = [] });

    private static IReadOnlyList<string> Errors(IReadOnlyList<GeneratedFile> files) =>
        CompileEmittedFiles(files)
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic => diagnostic.ToString())
            .ToList();

    [Fact]
    public void Two_versions_of_one_package_generated_into_different_namespaces_compile_into_one_assembly()
    {
        var versionOne = GenerateAlone(PackageIn("Shared.One", "1111", "same-name", "Asset"));
        var versionTwo = GenerateAlone(PackageIn("Shared.Two", "2222", "same-name", "Loan"));

        Errors([.. versionOne, .. versionTwo]).Should().BeEmpty();
    }

    [Fact]
    public void Two_packages_generated_into_one_namespace_clash_on_the_DamlPackage_class_and_nowhere_else()
    {
        var versionOne = GenerateAlone(PackageOf("1111", "same-name", "Asset"));
        var versionTwo = GenerateAlone(PackageOf("2222", "same-name", "Loan"));

        var errors = Errors([.. versionOne, .. versionTwo]);

        errors.Should().Contain(error => error.Contains("CS0101", StringComparison.Ordinal) && error.Contains("'DamlPackage'", StringComparison.Ordinal));
        errors.Should().NotContain(error => error.Contains("PackageRegistration", StringComparison.Ordinal));
    }

    [Fact]
    public void A_main_package_and_its_dependency_compile_with_their_registration_classes()
    {
        var dar = new DarModel
        {
            MainPackage = PackageOf("1111", "main-name", "Asset"),
            Dependencies = [PackageOf("2222", "dep-name", "Loan")],
        };

        var files = CreateGenerator(new CodeGenOptions { IncludeDependencies = true, NamespacePrefix = "Acme" }).Generate(dar);

        Errors(files).Should().BeEmpty();
    }

    [Fact]
    public void A_type_named_like_the_registration_class_makes_it_take_a_trailing_underscore_and_still_compile()
    {
        var package = PackageOf("1111", "main-name", "Asset");
        var withClashingRecord = new DamlPackage
        {
            PackageId = package.PackageId,
            Name = package.Name,
            Version = package.Version,
            LfVersion = package.LfVersion,
            Modules =
            [
                new DamlModule
                {
                    Name = "Shared.Module",
                    Templates = package.Modules[0].Templates,
                    DataTypes = [.. package.Modules[0].DataTypes, Record("PackageRegistration_1111")],
                    Interfaces = package.Modules[0].Interfaces,
                },
            ],
        };

        var files = GenerateAlone(withClashingRecord);

        files.Should().ContainSingle(file => file.RelativePath == "Shared/Module/PackageRegistration.cs")
            .Which.Content.Should().Contain("internal static class PackageRegistration_1111_");
        Errors(files).Should().BeEmpty();
    }

    [Fact]
    public void Two_packages_whose_registration_files_stamp_different_runtime_floors_compile_into_one_assembly_carrying_both()
    {
        var older = GenerateAlone(PackageIn("Shared.Older", "1111", "older", "Asset"));
        var newer = GenerateAlone(PackageIn("Shared.Newer", "2222", "newer", "Loan"))
            .Select(file => file.RelativePath.EndsWith("/PackageRegistration.cs", StringComparison.Ordinal)
                ? GeneratedFile.Text(file.RelativePath, file.Content.Replace(
                    "AssemblyMetadata(\"Daml.Runtime.MinimumVersion\", \"0.8.4\")",
                    "AssemblyMetadata(\"Daml.Runtime.MinimumVersion\", \"0.8.5\")",
                    StringComparison.Ordinal))
                : file)
            .ToList();

        var assembly = EmitToAssembly([.. older, .. newer]);

        assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(attribute => attribute.Key == "Daml.Runtime.MinimumVersion")
            .Select(attribute => attribute.Value)
            .Should().BeEquivalentTo(["0.8.4", "0.8.5"]);
    }
}
