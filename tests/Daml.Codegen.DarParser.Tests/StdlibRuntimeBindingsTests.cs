// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Globalization;
using Com.DigitalAsset.Daml.Lf.Archive.DamlLf;
using Com.DigitalAsset.Daml.Lf.Archive.DamlLf2;
using Daml.Codegen.CSharp.CodeGen;
using Daml.Codegen.Tooling;
using Daml.Codegen.Intermediate.Model;
using Daml.Testing.Roslyn;
using AwesomeAssertions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Daml.Codegen.DarParser.Tests;

public sealed class StdlibRuntimeBindingsTests
{
    private static readonly string StablePackagesDirectory =
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "stable-packages");

    private static readonly Lazy<IReadOnlyList<DamlPackage>> StablePackages = new(() =>
        Directory.EnumerateFiles(StablePackagesDirectory, "*.dalf", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(path => DalfReader.Parse(File.ReadAllBytes(path)))
            .ToList());

    private static readonly DamlPrimitive[] ArgumentPool =
    [
        DamlPrimitive.Int64, DamlPrimitive.Text, DamlPrimitive.Bool, DamlPrimitive.Party, DamlPrimitive.Date,
    ];

    private static IEnumerable<(string Module, string Name)> SerializableTypes() =>
        StablePackages.Value.SelectMany(package => package.Modules
            .SelectMany(module => module.DataTypes.Select(dataType => (module.Name, dataType.Name))));

    private static DamlTypeRef ReferenceTo((string Module, string Name) key) =>
        new(
            StablePackages.Value.Single(package => package.Modules.Any(module =>
                module.Name == key.Module && module.DataTypes.Any(dataType => dataType.Name == key.Name))).PackageId,
            key.Module,
            key.Name);

    private static DamlDataType Declaration((string Module, string Name) key) =>
        StablePackages.Value.SelectMany(package => package.Modules)
            .Single(module => module.Name == key.Module && module.DataTypes.Any(dataType => dataType.Name == key.Name))
            .DataTypes.Single(dataType => dataType.Name == key.Name);

    private static DamlType Applied((string Module, string Name) key)
    {
        var parameters = Declaration(key).TypeParams;
        var reference = ReferenceTo(key);
        return parameters.Count == 0
            ? reference
            : new DamlTypeApp(
                reference,
                parameters.Select((_, index) => (DamlType)new DamlPrimitiveType(ArgumentPool[index % ArgumentPool.Length])).ToList());
    }

    private static DarModel UserDarHoldingEveryGeneratedType()
    {
        var fields = StdlibRuntimeInventoryAccess.Generated
            .OrderBy(key => key, Comparer<(string Module, string Name)>.Default)
            .Select(key => new DamlFieldDefinition($"field{key.Name}", Applied(key)))
            .ToList();

        var module = new DamlModule
        {
            Name = "User.Holder",
            Templates = [],
            DataTypes = [new DamlDataType { Name = "Holder", Definition = new DamlRecordDefinition(fields) }],
            Interfaces = [],
        };
        return new DarModel
        {
            MainPackage = new DamlPackage
            {
                PackageId = "user-package-id",
                Name = "user-package",
                Version = new Version(1, 0, 0),
                LfVersion = "2.1",
                Modules = [module],
            },
            Dependencies = StablePackages.Value,
        };
    }

    private static List<Diagnostic> CompileErrors(IEnumerable<GeneratedFile> files) =>
        CSharpCompilation.Create(
                "stdlib-holder",
                files.Select(file => CSharpSyntaxTree.ParseText(file.Content, path: file.RelativePath)),
                ConsumerReferenceSet.Assemblies,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable))
            .GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToList();

    private static string Describe(IEnumerable<Diagnostic> diagnostics) =>
        string.Join("\n", diagnostics.Select(d => d.GetMessage(CultureInfo.InvariantCulture) + " @ " + d.Location));

    [Fact]
    public void Inventory_covers_every_serializable_type_the_stable_packages_declare()
    {
        var accountedFor = StdlibRuntimeInventoryAccess.HandMapped
            .Concat(StdlibRuntimeInventoryAccess.Generated)
            .Concat(StdlibRuntimeInventoryAccess.Excluded.Keys)
            .ToHashSet();

        var unaudited = SerializableTypes().Where(key => !accountedFor.Contains(key)).ToList();

        unaudited.Should().BeEmpty(
            "every serializable stdlib type must be hand-mapped, generated, or excluded with a reason");
    }

    [Fact]
    public void Inventory_generated_types_are_all_declared_by_the_stable_packages()
    {
        var declared = SerializableTypes().ToHashSet();

        StdlibRuntimeInventoryAccess.Generated.Where(key => !declared.Contains(key)).Should().BeEmpty();
    }

    [Fact]
    public void Inventory_pins_the_generated_type_count_at_thirty_five()
    {
        StdlibRuntimeInventoryAccess.Generated.Should().HaveCount(35);
    }

    [Fact]
    public void Inventory_hand_mapped_and_generated_types_do_not_overlap()
    {
        StdlibRuntimeInventoryAccess.HandMapped.Intersect(StdlibRuntimeInventoryAccess.Generated).Should().BeEmpty();
    }

    [Fact]
    public void Generate_writes_one_file_per_generated_type_in_the_stdlib_namespace()
    {
        var files = StdlibRuntimeBindings.Generate(StablePackages.Value);

        files.Should().HaveCount(35);
        files.Select(file => file.RelativePath).Should().Contain(["Ordering.cs", "Unit.cs", "Minstd.cs", "SrcLoc.cs", "Tuple20.cs", "Archive.cs"]);
        files.Should().OnlyContain(file => file.Content.Contains("namespace Daml.Runtime.Stdlib;", StringComparison.Ordinal));
    }

    [Fact]
    public void Generate_states_the_real_package_and_module_of_every_type_as_literals()
    {
        var files = StdlibRuntimeBindings.Generate(StablePackages.Value).ToDictionary(file => file.RelativePath, file => file.Content);

        foreach (var key in StdlibRuntimeInventoryAccess.Generated)
        {
            var expected =
                $"[global::Daml.Runtime.Data.DamlEntityAttribute(\"{ReferenceTo(key).PackageId}\", \"{key.Module}\", \"{key.Name}\")]";
            files[$"{key.Name}.cs"].Should().Contain(expected, key.Name);
        }
    }

    [Fact]
    public void Generate_states_no_synthetic_identity_and_emits_no_package_holder_or_registration()
    {
        var files = StdlibRuntimeBindings.Generate(StablePackages.Value);

        files.Select(file => file.RelativePath).Should().OnlyContain(path => !path.StartsWith("DamlPackage", StringComparison.Ordinal) && !path.StartsWith("PackageRegistration", StringComparison.Ordinal));
        files.Should().OnlyContain(file =>
            !file.Content.Contains(new string('0', 64), StringComparison.Ordinal)
            && !file.Content.Contains("DamlPackage.Id", StringComparison.Ordinal)
            && !file.Content.Contains("DamlPackageAttribute", StringComparison.Ordinal));
    }

    [Fact]
    public void Generate_states_the_identity_once_per_file_on_the_top_level_type_and_never_on_a_variant_case()
    {
        var files = StdlibRuntimeBindings.Generate(StablePackages.Value)
            .ToDictionary(file => file.RelativePath, file => file.Content.ReplaceLineEndings("\n"));

        files.Should().AllSatisfy(file =>
            file.Value.Split('\n').Count(line => line.Contains("DamlEntityAttribute", StringComparison.Ordinal)).Should().Be(1, file.Key));
        files["Validation.cs"].Should().Contain(
            "\n[global::Daml.Runtime.Data.DamlEntityAttribute(\"3cde94fe9be5c700fc1d9a8ad2277e2c1214609f8c52a5b4db77e466875b8cb7\", \"DA.Validation.Types\", \"Validation\")]\n" +
            "[global::System.Text.Json.Serialization.JsonConverter(typeof(global::Daml.Runtime.Serialization.DamlVariantJsonConverterFactory))]\n" +
            "public abstract record Validation<TErrs, TA>");
    }

    [Fact]
    public void Generate_pins_the_identity_of_minstd_to_the_package_that_declares_it()
    {
        var minstd = StdlibRuntimeBindings.Generate(StablePackages.Value).Single(file => file.RelativePath == "Minstd.cs");

        minstd.Content.Should().Contain("[global::Daml.Runtime.Data.DamlEntityAttribute(\"bfda48f9aa2c89c895cde538ec4b4946c7085959e031ad61bde616b9849155d7\", \"DA.Random.Types\", \"Minstd\")]");
    }

    [Fact]
    public void Generate_is_deterministic_across_runs()
    {
        var first = StdlibRuntimeBindings.Generate(StablePackages.Value);
        var second = StdlibRuntimeBindings.Generate(StablePackages.Value);

        first.Select(file => (file.RelativePath, file.Content))
            .Should().Equal(second.Select(file => (file.RelativePath, file.Content)));
    }

    [Fact]
    public void Generate_unit_wrapper_is_a_one_element_record_distinct_from_daml_unit()
    {
        var unit = Declaration(("GHC.Tuple", "Unit"));

        unit.TypeParams.Should().Equal("a");
        unit.Definition.Should().BeOfType<DamlRecordDefinition>().Which.Fields.Should().ContainSingle()
            .Which.Name.Should().Be("_1");
    }

    [Fact]
    public void Generate_minstd_is_a_single_constructor_variant_over_int64()
    {
        var minstd = Declaration(("DA.Random.Types", "Minstd"));

        var constructor = minstd.Definition.Should().BeOfType<DamlVariantDefinition>().Which.Constructors.Should().ContainSingle().Subject;
        constructor.Name.Should().Be("Minstd");
        constructor.ArgumentType.Should().Be(new DamlPrimitiveType(DamlPrimitive.Int64));
    }

    [Fact]
    public void Generate_srcloc_carries_seven_fields()
    {
        Declaration(("DA.Stack.Types", "SrcLoc")).Definition
            .Should().BeOfType<DamlRecordDefinition>().Which.Fields.Select(field => field.Name)
            .Should().Equal(
                "srcLocPackage", "srcLocModule", "srcLocFile", "srcLocStartLine", "srcLocStartCol", "srcLocEndLine", "srcLocEndCol");
    }

    [Fact]
    public void Failure_status_is_non_serializable_in_the_raw_archive_so_no_binding_exists_for_it()
    {
        var path = Path.Combine(StablePackagesDirectory, "lf-v2", "daml-stdlib", "DA.Internal.Fail.Types".Replace('.', '-') + ".dalf");
        var archive = Archive.Parser.ParseFrom(File.ReadAllBytes(path));
        var payload = ArchivePayload.Parser.ParseFrom(archive.Payload);
        var package = Package.Parser.ParseFrom(payload.DamlLf2);

        var declared = package.Modules.SelectMany(module => module.DataTypes).ToList();

        declared.Should().ContainSingle().Which.Serializable.Should().BeFalse();
        SerializableTypes().Should().NotContain(key => key.Module == "DA.Internal.Fail.Types");
    }

    [Fact]
    public void Generate_checked_in_bindings_match_a_fresh_run()
    {
        var checkedIn = Path.Combine(RepositoryRoot(), "src", "Daml.Runtime", "Stdlib", "Generated");

        var fresh = StdlibRuntimeBindings.Generate(StablePackages.Value);

        Directory.EnumerateFiles(checkedIn, "*.cs").Select(Path.GetFileName).Order(StringComparer.Ordinal)
            .Should().Equal(fresh.Select(file => file.RelativePath));
        foreach (var file in fresh)
        {
            File.ReadAllText(Path.Combine(checkedIn, file.RelativePath)).Should().Be(file.Content, file.RelativePath);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Emitted_user_record_holding_every_generated_type_compiles(bool includeDependencies)
    {
        var options = new CodeGenOptions
        {
            EnableNullableReferenceTypes = true,
            UseFileScopedNamespaces = true,
            IncludeDependencies = includeDependencies,
        };

        var files = new CSharpCodeGenerator(options).Generate(UserDarHoldingEveryGeneratedType());

        var errors = CompileErrors(files);
        errors.Should().BeEmpty("the generated stdlib bindings ship in Daml.Runtime, so user code must bind to them, got: {0}", Describe(errors));
    }

    [Fact]
    public void Emitted_user_record_references_generated_types_without_emitting_them()
    {
        var files = new CSharpCodeGenerator(new CodeGenOptions { IncludeDependencies = true })
            .Generate(UserDarHoldingEveryGeneratedType());

        files.Select(file => file.RelativePath).Should().BeEquivalentTo("User/Holder/Holder.cs", "User/Holder/DamlPackage.cs", "User/Holder/PackageRegistration.cs");
        files.Single(file => file.RelativePath == "User/Holder/Holder.cs").Content.Should()
            .Contain("global::Daml.Runtime.Stdlib.Tuple5<long, string, bool, global::Daml.Runtime.Data.Party, global::System.DateOnly> FieldTuple5")
            .And.Contain("global::Daml.Runtime.Stdlib.Validation<long, string> FieldValidation")
            .And.Contain("global::Daml.Runtime.Stdlib.Unit<long> FieldUnit");
    }

    private const string HostileName = "x\"; System.Environment.Exit(1); //";

    private static IReadOnlyList<DamlPackage> StablePackagesWithRewritten(
        (string Module, string Name) key, Func<DamlDataType, DamlDataType> rewrite) =>
        StablePackages.Value.Select(package => new DamlPackage
        {
            PackageId = package.PackageId,
            Name = package.Name,
            Version = package.Version,
            RawVersion = package.RawVersion,
            LfVersion = package.LfVersion,
            UpgradedPackageId = package.UpgradedPackageId,
            Modules = package.Modules.Select(module => new DamlModule
            {
                Name = module.Name,
                Templates = module.Templates,
                Interfaces = module.Interfaces,
                Constants = module.Constants,
                DataTypes = module.DataTypes
                    .Select(dataType => module.Name == key.Module && dataType.Name == key.Name ? rewrite(dataType) : dataType)
                    .ToList(),
            }).ToList(),
        }).ToList();

    private static DamlDataType WithDefinition(DamlDataType dataType, DamlDataTypeDefinition definition) =>
        new() { Name = dataType.Name, TypeParams = dataType.TypeParams, Serializable = dataType.Serializable, Definition = definition };

    private static DamlDataType WithFieldType(DamlDataType dataType, DamlType type)
    {
        var record = (DamlRecordDefinition)dataType.Definition;
        return WithDefinition(dataType, new DamlRecordDefinition(
            record.Fields.Select((field, index) => index == 0 ? field with { Type = type } : field).ToList()));
    }

    public static TheoryData<string, (string Module, string Name), Func<DamlDataType, DamlDataType>> HostileRewrites() =>
        new()
        {
            {
                "record field name", ("DA.Types", "Tuple4"),
                dataType => WithDefinition(dataType, new DamlRecordDefinition(
                    ((DamlRecordDefinition)dataType.Definition).Fields
                        .Select((field, index) => index == 0 ? field with { Name = HostileName } : field).ToList()))
            },
            {
                "variant constructor name", ("DA.Random.Types", "Minstd"),
                dataType => WithDefinition(dataType, new DamlVariantDefinition(
                    ((DamlVariantDefinition)dataType.Definition).Constructors
                        .Select(constructor => constructor with { Name = HostileName }).ToList()))
            },
            {
                "enum constructor name", ("GHC.Types", "Ordering"),
                dataType => WithDefinition(dataType, new DamlEnumDefinition(
                    ((DamlEnumDefinition)dataType.Definition).Constructors.Select(_ => HostileName).ToList()))
            },
            {
                "type parameter name", ("DA.Types", "Tuple4"),
                dataType => new DamlDataType
                {
                    Name = dataType.Name,
                    TypeParams = dataType.TypeParams.Select(_ => HostileName).ToList(),
                    Serializable = dataType.Serializable,
                    Definition = dataType.Definition,
                }
            },
            {
                "type variable name", ("DA.Types", "Tuple4"),
                dataType => WithFieldType(dataType, new DamlTypeVar(HostileName))
            },
            {
                "type reference name", ("DA.Types", "Tuple4"),
                dataType => WithFieldType(dataType, new DamlTypeRef(string.Empty, "DA.Types", HostileName))
            },
            {
                "type reference module", ("DA.Types", "Tuple4"),
                dataType => WithFieldType(dataType, new DamlTypeRef(string.Empty, HostileName, "Tuple4"))
            },
        };

    [Theory]
    [MemberData(nameof(HostileRewrites))]
    public void Generate_rejects_a_hostile_name_before_emitting_anything(
        string kind, (string Module, string Name) key, Func<DamlDataType, DamlDataType> rewrite)
    {
        var hostile = StablePackagesWithRewritten(key, rewrite);

        var generate = () => StdlibRuntimeBindings.Generate(hostile);

        generate.Should().Throw<InvalidDataException>(kind)
            .Which.Message.Should().Contain("System.Environment.Exit");
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !directory.EnumerateFiles("Daml.Codegen.CSharp.slnx").Any())
        {
            directory = directory.Parent;
        }
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found above the test output");
    }
}
