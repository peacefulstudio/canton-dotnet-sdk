// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Daml.Codegen.CSharp.CodeGen;
using Daml.Codegen.Intermediate.Model;
using Microsoft.CodeAnalysis;
using Xunit;
using static Daml.Codegen.CSharp.Tests.EmittedCodeCompilesTestHelpers;
using static Daml.Codegen.CSharp.Tests.TestHelpers.GeneratorFactory;

namespace Daml.Codegen.CSharp.Tests;

public class EmittedPackageRegistrationFileNameCompilesTests
{
    private static DamlDataType Record(string name) =>
        new()
        {
            Name = name,
            Definition = new DamlRecordDefinition([new DamlFieldDefinition("owner", new DamlPrimitiveType(DamlPrimitive.Party))]),
        };

    private static DamlChoice Ping() =>
        new()
        {
            Name = "Ping",
            Consuming = false,
            ArgumentType = new DamlPrimitiveType(DamlPrimitive.Unit),
            ReturnType = new DamlPrimitiveType(DamlPrimitive.Unit),
        };

    private static IReadOnlyList<GeneratedFile> GenerateWithTypeNamed(string typeName)
    {
        var package = new DamlPackage
        {
            PackageId = "1111",
            Name = "main-name",
            Version = new Version(1, 0, 0),
            LfVersion = "2.1",
            Modules =
            [
                new DamlModule
                {
                    Name = "Shared.Module",
                    Templates = [new DamlTemplate { Name = "Asset", Choices = [Ping()] }],
                    DataTypes = [Record("Asset"), Record(typeName)],
                    Interfaces = [],
                },
            ],
        };
        return CreateGenerator().Generate(new DarModel { MainPackage = package, Dependencies = [] });
    }

    [Theory]
    [InlineData("PackageRegistration")]
    [InlineData("PACKAGEREGISTRATION")]
    public void A_type_named_like_the_registration_file_compiles_beside_the_registration_class(string typeName)
    {
        var files = GenerateWithTypeNamed(typeName);

        files.Select(file => file.RelativePath).Should().Contain(
            ["Shared/Module/PackageRegistration_.cs", $"Shared/Module/{typeName}.cs"]);
        CompileEmittedFiles(files)
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Should().BeEmpty();
    }
}
