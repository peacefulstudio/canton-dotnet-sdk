// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Reflection;
using AwesomeAssertions;
using Daml.Codegen.CSharp.CodeGen;
using Daml.Codegen.Intermediate;
using Daml.Codegen.Intermediate.Model;
using Xunit;
using Type = System.Type;
using static Daml.Codegen.CSharp.Tests.EmittedCodeCompilesTestHelpers;
using static Daml.Codegen.CSharp.Tests.TestHelpers.GeneratorFactory;

namespace Daml.Codegen.CSharp.Tests;

/// <summary>
/// Pins which generated types of the conformance corpora state a Daml identity, and which, read
/// three ways: through Roslyn from the emitted source, through Roslyn from the compiled assembly,
/// and through reflection over the loaded assembly.
/// </summary>
public class DamlEntityIdentityCorpusTests
{
    private const string RichTypesPackageId = "3acb9f11503a1c56db40eb057c7f630247329f66bde28d381d31955a1b334a2c";

    private static readonly Lazy<IReadOnlyList<GeneratedFile>> RichTypes = new(() => GenerateSnapshot("richtypes"));

    private static IReadOnlyList<GeneratedFile> GenerateSnapshot(string snapshot)
    {
        var protoPath = Path.Combine(AppContext.BaseDirectory, "Snapshots", snapshot, "intermediate.binpb");
        using var stream = File.OpenRead(protoPath);
        return CreateGenerator().Generate(IntermediateDarReader.Read(IntermediateDar.Parser.ParseFrom(stream)));
    }

    private static DamlEntityIdentity RichTypesEntity(string entityName) => new(RichTypesPackageId, "RichTypes", entityName);

    private static DamlEntityIdentity SubmitShapesEntity(string entityName) => new(RichTypesPackageId, "SubmitShapes", entityName);

    private static readonly Dictionary<string, DamlEntityIdentity> RichTypesIdentities = new()
    {
        ["RichTypes.AnnotationView"] = RichTypesEntity("AnnotationView"),
        ["RichTypes.Asset"] = RichTypesEntity("Asset"),
        ["RichTypes.Box<TA>"] = RichTypesEntity("Box"),
        ["RichTypes.Branch"] = RichTypesEntity("Branch"),
        ["RichTypes.Crate<TA>"] = RichTypesEntity("Crate"),
        ["RichTypes.Describe"] = RichTypesEntity("Describe"),
        ["RichTypes.GenericResults"] = RichTypesEntity("GenericResults"),
        ["RichTypes.GenericResults.ReturnBox"] = RichTypesEntity("ReturnBox"),
        ["RichTypes.GenericResults.ReturnContractIds"] = RichTypesEntity("ReturnContractIds"),
        ["RichTypes.GenericResults.ReturnEither"] = RichTypesEntity("ReturnEither"),
        ["RichTypes.GenericResults.ReturnGenMap"] = RichTypesEntity("ReturnGenMap"),
        ["RichTypes.GenericResults.ReturnNestedOptional"] = RichTypesEntity("ReturnNestedOptional"),
        ["RichTypes.GenericResults.ReturnNonEmpty"] = RichTypesEntity("ReturnNonEmpty"),
        ["RichTypes.GenericResults.ReturnOptionalSuit"] = RichTypesEntity("ReturnOptionalSuit"),
        ["RichTypes.GenericResults.ReturnOptionalText"] = RichTypesEntity("ReturnOptionalText"),
        ["RichTypes.GenericResults.ReturnOutcome"] = RichTypesEntity("ReturnOutcome"),
        ["RichTypes.GenericResults.ReturnOutcomes"] = RichTypesEntity("ReturnOutcomes"),
        ["RichTypes.GenericResults.ReturnProfiles"] = RichTypesEntity("ReturnProfiles"),
        ["RichTypes.GenericResults.ReturnSet"] = RichTypesEntity("ReturnSet"),
        ["RichTypes.GenericResults.ReturnSlot"] = RichTypesEntity("ReturnSlot"),
        ["RichTypes.GenericResults.ReturnSuit"] = RichTypesEntity("ReturnSuit"),
        ["RichTypes.GenericResults.ReturnTextMap"] = RichTypesEntity("ReturnTextMap"),
        ["RichTypes.GenericResults.ReturnTuple"] = RichTypesEntity("ReturnTuple"),
        ["RichTypes.Grade"] = RichTypesEntity("Grade"),
        ["RichTypes.HoldingView"] = RichTypesEntity("HoldingView"),
        ["RichTypes.IAnnotated"] = RichTypesEntity("Annotated"),
        ["RichTypes.IHolding"] = RichTypesEntity("Holding"),
        ["RichTypes.Marker"] = RichTypesEntity("Marker"),
        ["RichTypes.Marker.Mint"] = RichTypesEntity("Mint"),
        ["RichTypes.NestedOptionalShapes"] = RichTypesEntity("NestedOptionalShapes"),
        ["RichTypes.NestedOptionalTails"] = RichTypesEntity("NestedOptionalTails"),
        ["RichTypes.NestedOptionalTails.EchoNestedOptionalTails"] = RichTypesEntity("EchoNestedOptionalTails"),
        ["RichTypes.OptionalCounts"] = RichTypesEntity("OptionalCounts"),
        ["RichTypes.OptionalTails"] = RichTypesEntity("OptionalTails"),
        ["RichTypes.OptionalTails.EchoOptionalTails"] = RichTypesEntity("EchoOptionalTails"),
        ["RichTypes.Outcome"] = RichTypesEntity("Outcome"),
        ["RichTypes.Outcome_Win"] = RichTypesEntity("Outcome.Win"),
        ["RichTypes.Profile"] = RichTypesEntity("Profile"),
        ["RichTypes.Reissue"] = RichTypesEntity("Reissue"),
        ["RichTypes.RichRecord"] = RichTypesEntity("RichRecord"),
        ["RichTypes.RichRecord.DescribeOutcome"] = RichTypesEntity("DescribeOutcome"),
        ["RichTypes.RichRecord.Ping"] = RichTypesEntity("Ping"),
        ["RichTypes.RichRecord.Relabel"] = RichTypesEntity("Relabel"),
        ["RichTypes.Slot<TA>"] = RichTypesEntity("Slot"),
        ["RichTypes.Split"] = RichTypesEntity("Split"),
        ["RichTypes.Suit"] = RichTypesEntity("Suit"),
        ["RichTypes.ThreeDeepOptionals"] = RichTypesEntity("ThreeDeepOptionals"),
        ["RichTypes.TrailingNote"] = RichTypesEntity("TrailingNote"),
        ["RichTypes.TypeCorners"] = RichTypesEntity("TypeCorners"),
        ["RichTypes.TypeCorners.Rebox"] = RichTypesEntity("Rebox"),
        ["SubmitShapes.Ephemeral"] = SubmitShapesEntity("Ephemeral"),
        ["SubmitShapes.EphemeralFactory"] = SubmitShapesEntity("EphemeralFactory"),
        ["SubmitShapes.EphemeralFactory.Churn"] = SubmitShapesEntity("Churn"),
        ["SubmitShapes.Ticket"] = SubmitShapesEntity("Ticket"),
        ["SubmitShapes.TicketDesk"] = SubmitShapesEntity("TicketDesk"),
        ["SubmitShapes.TicketDesk.Issue"] = SubmitShapesEntity("Issue"),
        ["SubmitShapes.TicketDesk.Pair"] = SubmitShapesEntity("Pair"),
        ["SubmitShapes.TicketDesk.Reserve"] = SubmitShapesEntity("Reserve"),
        ["SubmitShapes.TicketDesk.Retire"] = SubmitShapesEntity("Retire"),
    };

    public static TheoryData<string> Readers() => new("source", "compiled assembly");

    [Theory]
    [MemberData(nameof(Readers))]
    public void Richtypes_states_the_identity_of_exactly_the_types_that_stand_for_Daml_types(string origin)
    {
        DamlIdentityRoslynReader.Over(origin, RichTypes.Value).EntitiesByTypeName().Should().BeEquivalentTo(RichTypesIdentities);
    }

    [Fact]
    public void Richtypes_states_through_reflection_the_identity_its_Roslyn_readers_see()
    {
        var assembly = EmitToAssembly(RichTypes.Value);

        IdentitiesByReflection(assembly).Should().BeEquivalentTo(RichTypesIdentities);
    }

    [Fact]
    public void Richtypes_states_on_every_template_and_interface_the_identity_its_TemplateId_or_InterfaceId_names()
    {
        var assembly = EmitToAssembly(RichTypes.Value);

        var checkedIds = assembly.GetTypes()
            .Select(type => (Type: type, Id: StaticIdentifier(type, "TemplateId") ?? StaticIdentifier(type, "InterfaceId")))
            .Where(entry => entry.Id is not null)
            .Select(entry => (entry.Type.FullName, Attribute: EntityAttributeOf(entry.Type), entry.Id))
            .ToList();

        checkedIds.Select(entry => entry.FullName).Should().BeEquivalentTo(
            "RichTypes.Asset",
            "RichTypes.GenericResults",
            "RichTypes.IAnnotated",
            "RichTypes.IHolding",
            "RichTypes.Marker",
            "RichTypes.NestedOptionalShapes",
            "RichTypes.NestedOptionalTails",
            "RichTypes.OptionalCounts",
            "RichTypes.OptionalTails",
            "RichTypes.RichRecord",
            "RichTypes.ThreeDeepOptionals",
            "RichTypes.TypeCorners",
            "SubmitShapes.Ephemeral",
            "SubmitShapes.EphemeralFactory",
            "SubmitShapes.Ticket",
            "SubmitShapes.TicketDesk");
        checkedIds.Should().OnlyContain(entry => entry.Attribute == entry.Id && entry.Id!.PackageId == RichTypesPackageId);
    }

    private static Dictionary<string, DamlEntityIdentity> IdentitiesByReflection(Assembly assembly) =>
        assembly.GetTypes()
            .Select(type => (Type: type, Attribute: EntityAttributeOf(type)))
            .Where(entry => entry.Attribute is not null)
            .ToDictionary(entry => ReflectionDisplayName(entry.Type), entry => entry.Attribute!);

    private static DamlEntityIdentity? EntityAttributeOf(Type type) =>
        type.GetCustomAttributesData()
            .Where(attribute => attribute.AttributeType.FullName == "Daml.Runtime.Data.DamlEntityAttribute")
            .Select(attribute => new DamlEntityIdentity(
                (string)attribute.ConstructorArguments[0].Value!,
                (string)attribute.ConstructorArguments[1].Value!,
                (string)attribute.ConstructorArguments[2].Value!))
            .SingleOrDefault();

    private static DamlEntityIdentity? StaticIdentifier(Type type, string propertyName)
    {
        var property = type.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
        if (property?.PropertyType.FullName != "Daml.Runtime.Data.Identifier")
        {
            return null;
        }

        var identifier = property.GetValue(null)!;
        string Read(string name) => (string)identifier.GetType().GetProperty(name)!.GetValue(identifier)!;
        return new DamlEntityIdentity(Read("PackageId"), Read("ModuleName"), Read("EntityName"));
    }

    private static string ReflectionDisplayName(Type type)
    {
        var name = type.IsGenericTypeDefinition ? $"{type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)]}<{string.Join(", ", type.GetGenericArguments().Select(argument => argument.Name))}>" : type.Name;
        return type.DeclaringType is { } declaring ? $"{ReflectionDisplayName(declaring)}.{name}" : $"{type.Namespace}.{name}";
    }
}
