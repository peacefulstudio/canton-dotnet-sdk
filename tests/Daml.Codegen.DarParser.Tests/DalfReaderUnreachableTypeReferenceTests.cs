// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Com.DigitalAsset.Daml.Lf.Archive.DamlLf2;
using Daml.Codegen.DarParser;
using AwesomeAssertions;
using Xunit;
using Type = Com.DigitalAsset.Daml.Lf.Archive.DamlLf2.Type;

namespace Daml.Codegen.DarParser.Tests;

public sealed class DalfReaderUnreachableTypeReferenceTests
{
    private static Type InternedIndexOutOfRange() => new() { InternedType = 999 };

    private static Type ConstructorWithoutModule(DalfPackageBuilder builder) =>
        new() { Con = new Type.Types.Con { Tycon = new TypeConId { NameInternedDname = builder.DottedName("Orphan") } } };

    private static byte[] DalfWithStrippedRecordField(DalfPackageBuilder builder, Type fieldType)
    {
        var record = new DefDataType.Types.Fields();
        record.Fields_.Add(new FieldWithType { FieldInternedStr = builder.Intern("f"), Type = fieldType });
        var module = new Module { NameInternedDname = builder.DottedName("M") };
        module.DataTypes.Add(new DefDataType { NameInternedDname = builder.DottedName("R"), Record = record, Serializable = false });
        builder.Package.Modules.Add(module);
        return DalfTestFixtures.SerializeArchive(builder.Package);
    }

    private static byte[] DalfWithPooledStructHolding(DalfPackageBuilder builder, Type fieldType)
    {
        var structType = new Type.Types.Struct();
        structType.Fields.Add(new FieldWithType { FieldInternedStr = builder.Intern("f"), Type = fieldType });
        builder.Package.InternedTypes.Add(new Type { Struct = structType });
        return DalfTestFixtures.SerializeArchive(builder.Package);
    }

    [Fact]
    public void Parse_rejects_a_stripped_record_field_whose_type_is_an_out_of_range_interned_index()
    {
        var dalf = DalfWithStrippedRecordField(new DalfPackageBuilder(), InternedIndexOutOfRange());

        var act = () => DalfReader.Parse(dalf);

        act.Should().Throw<InvalidDataException>().WithMessage("*interned-type index 999*pool of size 0*");
    }

    [Fact]
    public void Parse_rejects_a_stripped_record_field_whose_type_constructor_carries_no_module()
    {
        var builder = new DalfPackageBuilder();
        var dalf = DalfWithStrippedRecordField(builder, ConstructorWithoutModule(builder));

        var act = () => DalfReader.Parse(dalf);

        act.Should().Throw<InvalidDataException>().WithMessage("*type reference carries no module reference*");
    }

    [Fact]
    public void Parse_rejects_a_pooled_struct_type_holding_an_out_of_range_interned_index()
    {
        var dalf = DalfWithPooledStructHolding(new DalfPackageBuilder(), InternedIndexOutOfRange());

        var act = () => DalfReader.Parse(dalf);

        act.Should().Throw<InvalidDataException>().WithMessage("*interned-type index 999*pool of size 0*");
    }

    [Fact]
    public void Parse_rejects_a_pooled_struct_type_holding_a_type_constructor_that_carries_no_module()
    {
        var builder = new DalfPackageBuilder();
        var dalf = DalfWithPooledStructHolding(builder, ConstructorWithoutModule(builder));

        var act = () => DalfReader.Parse(dalf);

        act.Should().Throw<InvalidDataException>().WithMessage("*type reference carries no module reference*");
    }
}
