// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Daml.Codegen.CSharp.CodeGen;
using Daml.Codegen.Intermediate.Model;
using Xunit;
using static Daml.Codegen.CSharp.Tests.TestHelpers.GeneratorFactory;

namespace Daml.Codegen.CSharp.Tests;

public class DriftDetectionDependencySourcesTests
{
    private static DamlModule DataModule(string moduleName, string recordName) =>
        new()
        {
            Name = moduleName,
            Templates = [],
            DataTypes =
            [
                new DamlDataType
                {
                    Name = recordName,
                    Definition = new DamlRecordDefinition([new DamlFieldDefinition("owner", new DamlPrimitiveType(DamlPrimitive.Party))]),
                },
            ],
            Interfaces = [],
        };

    private static DamlPackage Package(string packageId, string name, DamlModule module) =>
        new() { PackageId = packageId, Name = name, Version = new Version(1, 0, 0), LfVersion = "2.1", Modules = [module] };

    [Fact]
    public void MainAndNonStdlibDependencySources_refuses_two_runs_that_emit_one_path_with_different_content()
    {
        var dar = new DarModel
        {
            MainPackage = Package("mainid", "main", DataModule("Common", "Asset")),
            Dependencies = [Package("depid", "dep", DataModule("Common", "Loan"))],
        };
        var generator = CreateGenerator();

        var merging = () => DriftDetectionTests.MainAndNonStdlibDependencySources(generator, dar, generator.Generate(dar));

        merging.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("Common/DamlPackage.cs");
    }

    [Fact]
    public void MainAndNonStdlibDependencySources_keeps_one_copy_of_a_file_two_runs_emit_identically()
    {
        var dar = new DarModel
        {
            MainPackage = Package("mainid", "main", DataModule("Main", "Asset")),
            Dependencies = [Package("depid", "dep", DataModule("Dep", "Loan"))],
        };
        var mainWithDependencies = CreateGenerator(new CodeGenOptions { IncludeDependencies = true, EnableNullableReferenceTypes = true, UseFileScopedNamespaces = true }).Generate(dar);

        var merged = DriftDetectionTests.MainAndNonStdlibDependencySources(CreateGenerator(), dar, mainWithDependencies);

        merged.Select(file => file.RelativePath).Should().BeEquivalentTo(
            "Main/Asset.cs", "Main/DamlPackage.cs", "Main/PackageRegistration.cs",
            "Dep/Loan.cs", "Dep/DamlPackage.cs", "Dep/PackageRegistration.cs");
    }
}
