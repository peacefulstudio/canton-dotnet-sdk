// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Com.DigitalAsset.Daml.Lf.Archive.DamlLf2;
using Daml.Codegen.DarParser;
using AwesomeAssertions;
using Xunit;
using Type = Com.DigitalAsset.Daml.Lf.Archive.DamlLf2.Type;

namespace Daml.Codegen.DarParser.Tests;

public sealed class DalfReaderTemplateImplementsReferenceTests
{
    [Fact]
    public void Parse_rejects_a_template_implements_reference_whose_package_import_index_is_out_of_range()
    {
        var builder = new DalfPackageBuilder();
        builder.Package.PackageImports = new PackageImports { ImportedPackages = { "dep-a" } };
        var moduleDn = builder.DottedName("M");
        var template = new DefTemplate
        {
            Signatories = DalfTestFixtures.DeclaredNoParties(),
            Observers = DalfTestFixtures.DeclaredNoParties(),
            TyconInternedDname = builder.DottedName("T"),
            ParamInternedStr = builder.Intern("this"),
        };
        template.Implements.Add(new DefTemplate.Types.Implements
        {
            Interface = new TypeConId
            {
                Module = new ModuleId
                {
                    PackageId = new SelfOrImportedPackageId { PackageImportId = 7 },
                    ModuleNameInternedDname = moduleDn,
                },
                NameInternedDname = builder.DottedName("IFace"),
            },
        });
        var module = new Module { NameInternedDname = moduleDn };
        module.Templates.Add(template);
        builder.Package.Modules.Add(module);

        var act = () => DalfReader.Parse(DalfTestFixtures.SerializeArchive(builder.Package));

        act.Should().Throw<InvalidDataException>()
            .WithMessage("*package-import index 7*");
    }

    [Fact]
    public void Parse_rejects_a_template_implements_reference_carrying_no_module()
    {
        var builder = new DalfPackageBuilder();
        var moduleDn = builder.DottedName("M");
        var template = new DefTemplate
        {
            Signatories = DalfTestFixtures.DeclaredNoParties(),
            Observers = DalfTestFixtures.DeclaredNoParties(),
            TyconInternedDname = builder.DottedName("T"),
            ParamInternedStr = builder.Intern("this"),
        };
        template.Implements.Add(new DefTemplate.Types.Implements
        {
            Interface = new TypeConId { NameInternedDname = builder.DottedName("IFace") },
        });
        var module = new Module { NameInternedDname = moduleDn };
        module.Templates.Add(template);
        builder.Package.Modules.Add(module);

        var act = () => DalfReader.Parse(DalfTestFixtures.SerializeArchive(builder.Package));

        act.Should().Throw<InvalidDataException>()
            .WithMessage(
                "*carries no module reference*",
                "the reader resolves the package reference before the module and type names, so the "
                + "absent module surfaces as a diagnostic naming the archive rather than as a NullReferenceException");
    }

    [Fact]
    public void Parse_rejects_a_template_implements_reference_whose_package_id_has_no_case_set()
    {
        var builder = new DalfPackageBuilder();
        var moduleDn = builder.DottedName("M");
        var template = new DefTemplate
        {
            Signatories = DalfTestFixtures.DeclaredNoParties(),
            Observers = DalfTestFixtures.DeclaredNoParties(),
            TyconInternedDname = builder.DottedName("T"),
            ParamInternedStr = builder.Intern("this"),
        };
        template.Implements.Add(new DefTemplate.Types.Implements
        {
            Interface = new TypeConId
            {
                Module = new ModuleId
                {
                    PackageId = new SelfOrImportedPackageId(),
                    ModuleNameInternedDname = moduleDn,
                },
                NameInternedDname = builder.DottedName("IFace"),
            },
        });
        var module = new Module { NameInternedDname = moduleDn };
        module.Templates.Add(template);
        builder.Package.Modules.Add(module);

        var act = () => DalfReader.Parse(DalfTestFixtures.SerializeArchive(builder.Package));

        act.Should().Throw<InvalidDataException>()
            .WithMessage(
                "*no package-id case set*",
                "an unset discriminator otherwise resolved to the empty package id, minting a "
                + "self-referential DamlTypeRef for an interface this package does not define");
    }
}
