// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Xunit;

namespace Daml.Runtime.Tests;

public class CommandMemberValidationTests
{
    private sealed record Marker : IDamlType
    {
        public static DamlTypeDescriptor DamlTypeId { get; } =
            new(new Identifier("pkg", "Module", "Marker"), DamlTypeKind.Template, "marker-pkg");
    }

    private static readonly Identifier Template = new("pkg", "Module", "Template");
    private static readonly ContractId<Marker> Contract = new("cid-1");
    private static readonly ChoiceName Choice = new("Transfer");
    private static readonly DamlRecord Record = DamlRecord.Create();
    private static readonly DamlValue Argument = new DamlText("argument");

    public static TheoryData<string, string, Func<object>> NullMembers() => new()
    {
        { "CreateCommand TemplateId", "TemplateId", () => new CreateCommand(null!, Record) },
        { "CreateCommand CreateArguments", "CreateArguments", () => new CreateCommand(Template, null!) },
        { "ExerciseCommand TemplateId", "TemplateId", () => new ExerciseCommand(null!, Contract, Choice, Argument) },
        { "ExerciseCommand ContractId", "ContractId", () => new ExerciseCommand(Template, null!, Choice, Argument) },
        { "ExerciseCommand ChoiceArgument", "ChoiceArgument", () => new ExerciseCommand(Template, Contract, Choice, null!) },
        { "ExerciseByKeyCommand TemplateId", "TemplateId", () => new ExerciseByKeyCommand(null!, Argument, Choice, Argument) },
        { "ExerciseByKeyCommand ContractKey", "ContractKey", () => new ExerciseByKeyCommand(Template, null!, Choice, Argument) },
        { "ExerciseByKeyCommand ChoiceArgument", "ChoiceArgument", () => new ExerciseByKeyCommand(Template, Argument, Choice, null!) },
        { "CreateAndExerciseCommand TemplateId", "TemplateId", () => new CreateAndExerciseCommand(null!, Record, Choice, Argument) },
        { "CreateAndExerciseCommand CreateArguments", "CreateArguments", () => new CreateAndExerciseCommand(Template, null!, Choice, Argument) },
        { "CreateAndExerciseCommand ChoiceArgument", "ChoiceArgument", () => new CreateAndExerciseCommand(Template, Record, Choice, null!) },
    };

    public static TheoryData<string, Func<object>> DefaultChoiceNames() => new()
    {
        { "ExerciseCommand", () => new ExerciseCommand(Template, Contract, default, Argument) },
        { "ExerciseByKeyCommand", () => new ExerciseByKeyCommand(Template, Argument, default, Argument) },
        { "CreateAndExerciseCommand", () => new CreateAndExerciseCommand(Template, Record, default, Argument) },
    };

    public static TheoryData<string, Func<object>> UnaddressablePackageNames() => new()
    {
        { "CreateCommand whitespace", () => new CreateCommand(Template, Record) { PackageName = "  " } },
        { "CreateCommand prefixed", () => new CreateCommand(Template, Record) { PackageName = "#pkg" } },
        { "ExerciseCommand whitespace", () => new ExerciseCommand(Template, Contract, Choice, Argument) { PackageName = "  " } },
        { "ExerciseCommand prefixed", () => new ExerciseCommand(Template, Contract, Choice, Argument) { PackageName = "#pkg" } },
        { "ExerciseByKeyCommand whitespace", () => new ExerciseByKeyCommand(Template, Argument, Choice, Argument) { PackageName = "  " } },
        { "ExerciseByKeyCommand prefixed", () => new ExerciseByKeyCommand(Template, Argument, Choice, Argument) { PackageName = "#pkg" } },
        { "CreateAndExerciseCommand whitespace", () => new CreateAndExerciseCommand(Template, Record, Choice, Argument) { PackageName = "  " } },
        { "CreateAndExerciseCommand prefixed", () => new CreateAndExerciseCommand(Template, Record, Choice, Argument) { PackageName = "#pkg" } },
    };

    [Theory]
    [MemberData(nameof(NullMembers))]
    public void Constructor_rejects_a_null_member(string caseName, string parameterName, Func<object> build)
    {
        var act = () => build();

        act.Should().Throw<ArgumentNullException>().WithParameterName(parameterName, because: caseName);
    }

    [Theory]
    [MemberData(nameof(DefaultChoiceNames))]
    public void Constructor_rejects_a_default_choice_name(string caseName, Func<object> build)
    {
        var act = () => build();

        act.Should().Throw<ArgumentException>().WithParameterName("Choice", because: caseName);
    }

    [Theory]
    [MemberData(nameof(UnaddressablePackageNames))]
    public void PackageName_rejects_a_value_a_submission_cannot_address_by(string caseName, Func<object> build)
    {
        var act = () => build();

        act.Should().Throw<ArgumentException>().WithParameterName("PackageName", because: caseName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("-no-package-metadata")]
    [InlineData("UnknownPackage")]
    [InlineData("my-package")]
    public void PackageName_accepts_absent_placeholder_and_bare_names(string? packageName)
    {
        var command = new CreateCommand(Template, Record) { PackageName = packageName };

        command.PackageName.Should().Be(packageName);
    }

    [Fact]
    public void With_expression_rejects_a_null_choice_argument()
    {
        var command = new ExerciseCommand(Template, Contract, Choice, Argument);

        var act = () => command with { ChoiceArgument = null! };

        act.Should().Throw<ArgumentNullException>().WithParameterName("ChoiceArgument");
    }
}
