// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using AwesomeAssertions;
using Daml.Codegen.CSharp.CodeGen;
using Daml.Codegen.Intermediate.Model;
using Daml.Testing.Roslyn;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;
using static Daml.Codegen.CSharp.Tests.EmittedCodeCompilesTestHelpers;
using static Daml.Codegen.CSharp.Tests.TestHelpers.GeneratorFactory;

namespace Daml.Codegen.CSharp.Tests;

/// <summary>
/// Pins that output generated with <see cref="CodeGenOptions.EnableNullableReferenceTypes"/> off
/// compiles with warnings as errors, whatever the consuming project's nullable setting. The
/// emitted files are marked auto-generated, so the compiler holds them to a disabled nullable
/// context unless they open one themselves, and a nullable reference annotation written there is
/// CS8669. Optionals of value types keep their <c>?</c>: they are <c>Nullable&lt;T&gt;</c>, not annotations.
/// </summary>
public class EmittedNullableDisabledCompilesTests
{
    private static readonly DamlType Text = new DamlPrimitiveType(DamlPrimitive.Text);
    private static readonly DamlType PartyType = new DamlPrimitiveType(DamlPrimitive.Party);

    private static DamlType Opt(DamlType inner) => new DamlOptionalType(inner);

    private static DamlType Local(string name) => new DamlTypeRef("", "Test.Module", name);

    private static DarModel Package()
    {
        var module = new DamlModule
        {
            Name = "Test.Module",
            Templates =
            [
                new DamlTemplate
                {
                    Name = "Ledger",
                    Key = PartyType,
                    Signatories = DamlPartyAnalysis.Static([new DamlPartyPayloadField("owner")]),
                    Choices =
                    [
                        new DamlChoice
                        {
                            Name = "Annotate",
                            Consuming = false,
                            ArgumentType = Local("Note"),
                            ReturnType = Opt(Text),
                            Controllers = DamlPartyAnalysis.Static([new DamlPartyPayloadField("owner")]),
                        },
                        new DamlChoice
                        {
                            Name = "Notes",
                            Consuming = false,
                            ArgumentType = new DamlPrimitiveType(DamlPrimitive.Unit),
                            ReturnType = new DamlListType(Opt(Text)),
                            Controllers = DamlPartyAnalysis.Static([new DamlPartyPayloadField("owner")]),
                        },
                    ],
                },
            ],
            DataTypes =
            [
                new DamlDataType
                {
                    Name = "Ledger",
                    Definition = new DamlRecordDefinition(
                    [
                        new DamlFieldDefinition("owner", PartyType),
                        new DamlFieldDefinition("remark", Opt(Text)),
                        new DamlFieldDefinition("count", Opt(new DamlPrimitiveType(DamlPrimitive.Int64))),
                        new DamlFieldDefinition("delegate", Opt(PartyType)),
                        new DamlFieldDefinition("shade", Opt(Local("Shade"))),
                        new DamlFieldDefinition("note", Opt(Local("Note"))),
                        new DamlFieldDefinition("choice", Opt(Local("Pick"))),
                        new DamlFieldDefinition("previous", Opt(new DamlContractIdType(Local("Ledger")))),
                        new DamlFieldDefinition("tags", new DamlListType(Opt(Text))),
                        new DamlFieldDefinition("labels", Opt(new DamlListType(Text))),
                        new DamlFieldDefinition("byName", new DamlTextMapType(Opt(Text))),
                        new DamlFieldDefinition("boxed", new DamlTypeApp(Local("Box"), [Opt(Text)])),
                    ]),
                },
                new DamlDataType
                {
                    Name = "Note",
                    Definition = new DamlRecordDefinition([new DamlFieldDefinition("text", Opt(Text))]),
                },
                new DamlDataType
                {
                    Name = "Pick",
                    Definition = new DamlVariantDefinition(
                    [
                        new DamlVariantConstructor("Picked", Opt(Text)),
                        new DamlVariantConstructor("Unpicked", new DamlPrimitiveType(DamlPrimitive.Unit)),
                    ]),
                },
                new DamlDataType
                {
                    Name = "Box",
                    TypeParams = ["a"],
                    Definition = new DamlRecordDefinition([new DamlFieldDefinition("content", new DamlTypeVar("a"))]),
                },
                new DamlDataType { Name = "Shade", Definition = new DamlEnumDefinition(["Light", "Dark"]) },
            ],
            Interfaces = [],
        };

        return new DarModel
        {
            MainPackage = new DamlPackage
            {
                PackageId = "test-package-id",
                Name = "test-package",
                Version = new Version(2, 0, 0),
                LfVersion = "2.1",
                UpgradedPackageId = "test-package-previous-id",
                Modules = [module],
                DependencyReferences = [],
            },
            Dependencies = [],
        };
    }

    public static TheoryData<NullableContextOptions> ConsumerNullableSettings() =>
        [NullableContextOptions.Enable, NullableContextOptions.Disable];

    [Theory]
    [MemberData(nameof(ConsumerNullableSettings))]
    public void Emitted_code_with_nullable_reference_types_off_compiles_without_warnings(NullableContextOptions consumerNullable)
    {
        var files = CreateGenerator(new CodeGenOptions
        {
            EnableNullableReferenceTypes = false,
            UseFileScopedNamespaces = true,
            GenerateXmlDocs = true,
        }).Generate(Package());

        var diagnostics = EmittedCodeLanguageVersions
            .SelectMany(languageVersion => Compile(files, languageVersion, consumerNullable))
            .Where(d => d.Severity >= DiagnosticSeverity.Warning)
            .ToList();

        diagnostics.Should().BeEmpty(
            "output generated with nullable reference types off must build under TreatWarningsAsErrors, but got: {0}",
            string.Join("\n", diagnostics.Select(d => d.Id + " " + d.GetMessage(CultureInfo.InvariantCulture) + " @ " + d.Location)));
    }

    private static IEnumerable<Diagnostic> Compile(
        IReadOnlyList<GeneratedFile> files,
        LanguageVersion languageVersion,
        NullableContextOptions consumerNullable)
    {
        var parseOptions = new CSharpParseOptions(languageVersion);
        var trees = files
            .Where(f => f.RelativePath.EndsWith(".cs", StringComparison.Ordinal))
            .Select(f => CSharpSyntaxTree.ParseText(f.Content, parseOptions, path: f.RelativePath));

        return CSharpCompilation.Create(
            assemblyName: "EmittedNullableDisabledCompilesTests-emit",
            syntaxTrees: trees,
            references: ConsumerReferenceSet.Assemblies,
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: consumerNullable))
            .GetDiagnostics();
    }
}
