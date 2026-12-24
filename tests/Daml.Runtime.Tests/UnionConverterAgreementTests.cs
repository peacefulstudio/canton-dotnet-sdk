// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using System.Text.Json.Serialization;
using AwesomeAssertions;
using Daml.Runtime.Commands;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Daml.Runtime.Outcomes;
using Daml.Runtime.Serialization;
using Daml.Runtime.Stdlib;
using Daml.Runtime.Streams;
using Xunit;

namespace Daml.Runtime.Tests;

/// <summary>
/// Every <c>"$case"</c>-discriminated union converter the runtime ships reads the same malformed
/// discriminator and duplicate-member JSON the same way, under the same options — on bare
/// <see cref="JsonSerializerOptions"/> and on <see cref="DamlJsonConverters.AddDamlConverters"/>
/// alike.
/// </summary>
public class UnionConverterAgreementTests
{
    private const string IouJson = """{"PackageId":"pkg","ModuleName":"Main","EntityName":"Iou","FullyQualifiedName":"Main:Iou"}""";

    private const string CreatedTreeEventJson =
        """{"$case":"Created","EventId":"1:1","ContractId":"00c0ffee","TemplateId":""" + IouJson
        + ""","CreateArguments":{"RecordId":null,"Fields":[{"Label":"n","Value":{"$case":"DamlInt64","Value":1}}]},"WitnessParties":["Alice"],"Signatories":["Alice"],"Observers":[],"ContractKey":null,"CreatedAt":null,"InterfaceIds":[],"UndecodedCreateArguments":null,"PackageName":null,"AcsDelta":true}""";

    private const string Int64Json = """{"$case":"DamlInt64","Value":1}""";

    private sealed record UnionSample(Type Type, string CaseName, string Json, string Member, string MemberJson);

    private static readonly Dictionary<string, UnionSample> Samples = new()
    {
        ["Optional"] = new(typeof(Optional<string>), "Some", """{"$case":"Some","Value":"c"}""", "Value", "\"c\""),
        ["Either"] = new(typeof(Either<string, int>), "Left", """{"$case":"Left","Value":"e"}""", "Value", "\"e\""),
        ["DeduplicationPeriod"] = new(typeof(DeduplicationPeriod), "Offset", """{"$case":"Offset","Start":42}""", "Start", "42"),
        ["TransportStatus"] = new(typeof(TransportStatus), "Grpc", """{"$case":"Grpc","StatusCode":14}""", "StatusCode", "14"),
        ["ExerciseOutcome"] = new(typeof(ExerciseOutcome<long>), "One", """{"$case":"One","Result":42}""", "Result", "42"),
        ["ContractStreamEvent"] = new(typeof(ContractStreamEvent<TestTemplate>), "Checkpoint", """{"$case":"Checkpoint","Offset":6}""", "Offset", "6"),
        ["InterfaceStreamEvent"] = new(typeof(InterfaceStreamEvent<SampleInterface, SampleView>), "Checkpoint", """{"$case":"Checkpoint","Offset":6}""", "Offset", "6"),
        ["AcsSnapshotEntry"] = new(typeof(AcsSnapshotEntry<TestTemplate>), "Checkpoint", """{"$case":"Checkpoint","Resume":{"Offset":6}}""", "Resume", """{"Offset":6}"""),
        ["InterfaceAcsSnapshotEntry"] = new(typeof(InterfaceAcsSnapshotEntry<SampleInterface, SampleView>), "Checkpoint", """{"$case":"Checkpoint","Resume":{"Offset":6}}""", "Resume", """{"Offset":6}"""),
        ["TreeEvent"] = new(typeof(TreeEvent), "Created", CreatedTreeEventJson, "EventId", "\"1:1\""),
        ["DamlValue.DamlInt64"] = new(typeof(DamlValue), "DamlInt64", """{"$case":"DamlInt64","Value":1}""", "Value", "1"),
        ["DamlValue.DamlOptional"] = new(typeof(DamlValue), "DamlOptional", $$"""{"$case":"DamlOptional","Value":{{Int64Json}}}""", "Value", Int64Json),
        ["DamlValue.DamlOptionalChain"] = new(typeof(DamlValue), "DamlOptionalChain", $$"""{"$case":"DamlOptionalChain","Value":{{Int64Json}}}""", "Value", Int64Json),
        ["DamlValue.DamlList"] = new(typeof(DamlValue), "DamlList", $$"""{"$case":"DamlList","Values":[{{Int64Json}}]}""", "Values", $"[{Int64Json}]"),
        ["DamlValue.DamlTextMap"] = new(typeof(DamlValue), "DamlTextMap", $$"""{"$case":"DamlTextMap","Entries":[{"Key":"k","Value":{{Int64Json}}}]}""", "Entries", $$"""[{"Key":"k","Value":{{Int64Json}}}]"""),
        ["DamlValue.DamlGenMap"] = new(typeof(DamlValue), "DamlGenMap", $$"""{"$case":"DamlGenMap","Entries":[{"Key":{{Int64Json}},"Value":{{Int64Json}}}]}""", "Entries", $$"""[{"Key":{{Int64Json}},"Value":{{Int64Json}}}]"""),
        ["DamlValue.DamlRecord"] = new(typeof(DamlValue), "DamlRecord", $$"""{"$case":"DamlRecord","RecordId":null,"Fields":[{"Label":"n","Value":{{Int64Json}}}]}""", "Fields", $$"""[{"Label":"n","Value":{{Int64Json}}}]"""),
        ["DamlValue.DamlVariant"] = new(typeof(DamlValue), "DamlVariant", $$"""{"$case":"DamlVariant","VariantId":null,"Constructor":"C","Value":{{Int64Json}}}""", "Constructor", "\"C\""),
        ["TreeEvent.nested DamlValue"] = new(typeof(TreeEvent), "DamlList", CreatedTreeEventJson.Replace(Int64Json, """{"$case":"DamlList","Values":[]}""", StringComparison.Ordinal), "Values", "[]"),
        ["DamlVariant"] = new(typeof(SampleVariant), "Circle", """{"$case":"Circle","Radius":1}""", "Radius", "1"),
    };

    private static readonly HashSet<string> TreatsDuplicateMembersAsOptional =
    [
        "TreeEvent",
        "TreeEvent.nested DamlValue",
        "DamlValue.DamlOptional",
        "DamlValue.DamlOptionalChain",
        "DamlValue.DamlList",
        "DamlValue.DamlTextMap",
        "DamlValue.DamlGenMap",
        "DamlValue.DamlRecord",
        "DamlValue.DamlVariant",
    ];

    public static TheoryData<string, bool, bool, bool> EveryUnionUnderEveryOptionSet()
    {
        var data = new TheoryData<string, bool, bool, bool>();
        foreach (var union in Samples.Keys)
        {
            foreach (var registered in new[] { false, true })
            {
                foreach (var allowDuplicates in new[] { false, true })
                {
                    foreach (var caseInsensitive in new[] { false, true })
                    {
                        data.Add(union, registered, allowDuplicates, caseInsensitive);
                    }
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(EveryUnionUnderEveryOptionSet))]
    public void A_well_formed_union_reads_under_every_option_set(
        string union, bool registered, bool allowDuplicates, bool caseInsensitive)
    {
        var sample = Samples[union];

        var act = () => Read(sample, sample.Json, registered, allowDuplicates, caseInsensitive);

        act.Should().NotThrow();
    }

    [Theory]
    [MemberData(nameof(EveryUnionUnderEveryOptionSet))]
    public void A_repeated_discriminator_naming_another_case_is_refused(
        string union, bool registered, bool allowDuplicates, bool caseInsensitive)
    {
        var sample = Samples[union];
        var json = AfterDiscriminator(sample, ",\"$case\":\"Bogus\"");

        var act = () => Read(sample, json, registered, allowDuplicates, caseInsensitive);

        act.Should().Throw<JsonException>();
    }

    [Theory]
    [MemberData(nameof(EveryUnionUnderEveryOptionSet))]
    public void A_repeated_discriminator_naming_the_same_case_is_refused(
        string union, bool registered, bool allowDuplicates, bool caseInsensitive)
    {
        var sample = Samples[union];
        var json = AfterDiscriminator(sample, $",\"$case\":\"{sample.CaseName}\"");

        var act = () => Read(sample, json, registered, allowDuplicates, caseInsensitive);

        act.Should().Throw<JsonException>();
    }

    [Theory]
    [MemberData(nameof(EveryUnionUnderEveryOptionSet))]
    public void A_repeated_payload_member_is_refused_except_where_duplicates_are_allowed_and_the_reader_honours_that(
        string union, bool registered, bool allowDuplicates, bool caseInsensitive)
    {
        var sample = Samples[union];
        var json = AfterDiscriminator(sample, $",\"{sample.Member}\":{sample.MemberJson}");

        var act = () => Read(sample, json, registered, allowDuplicates, caseInsensitive);

        if (allowDuplicates && TreatsDuplicateMembersAsOptional.Contains(union))
        {
            act.Should().NotThrow();
        }
        else
        {
            act.Should().Throw<JsonException>();
        }
    }

    [Theory]
    [MemberData(nameof(EveryUnionUnderEveryOptionSet))]
    public void An_upper_case_discriminator_member_is_not_the_discriminator(
        string union, bool registered, bool allowDuplicates, bool caseInsensitive)
    {
        var sample = Samples[union];
        var json = sample.Json.Replace("\"$case\"", "\"$CASE\"", StringComparison.Ordinal);

        var act = () => Read(sample, json, registered, allowDuplicates, caseInsensitive);

        act.Should().Throw<JsonException>().WithMessage("*missing the \"$case\" discriminator*");
    }

    [Theory]
    [MemberData(nameof(EveryUnionUnderEveryOptionSet))]
    public void An_upper_case_discriminator_member_beside_the_real_one_is_an_ordinary_member(
        string union, bool registered, bool allowDuplicates, bool caseInsensitive)
    {
        var sample = Samples[union];
        var json = AfterDiscriminator(sample, $",\"$CASE\":\"{sample.CaseName}\"");

        var act = () => Read(sample, json, registered, allowDuplicates, caseInsensitive);

        act.Should().NotThrow();
    }

    [Theory]
    [MemberData(nameof(EveryUnionUnderEveryOptionSet))]
    public void Payload_member_names_follow_PropertyNameCaseInsensitive(
        string union, bool registered, bool allowDuplicates, bool caseInsensitive)
    {
        var sample = Samples[union];
        var json = sample.Json.Replace(
            $"\"{sample.Member}\":", $"\"{sample.Member.ToUpperInvariant()}\":", StringComparison.Ordinal);

        var original = Read(sample, sample.Json, registered, allowDuplicates, caseInsensitive);
        var recased = () => Read(sample, json, registered, allowDuplicates, caseInsensitive);

        if (caseInsensitive)
        {
            recased.Should().NotThrow().Which.Should().Be(original);
        }
    }

    private static string AfterDiscriminator(UnionSample sample, string insertion) =>
        sample.Json.Replace(
            $"\"$case\":\"{sample.CaseName}\"",
            $"\"$case\":\"{sample.CaseName}\"{insertion}",
            StringComparison.Ordinal);

    private static object? Read(UnionSample sample, string json, bool registered, bool allowDuplicates, bool caseInsensitive)
    {
        var options = new JsonSerializerOptions
        {
            AllowDuplicateProperties = allowDuplicates,
            PropertyNameCaseInsensitive = caseInsensitive,
        };
        if (registered)
        {
            options.AddDamlConverters();
        }

        return JsonSerializer.Deserialize(json, sample.Type, options);
    }

    [JsonConverter(typeof(DamlVariantJsonConverterFactory))]
    public abstract record SampleVariant
    {
        public sealed record Circle(long Radius) : SampleVariant;
    }

    private interface SampleInterface : IDamlInterface, IHasView<SampleView>
    {
        static Identifier IDamlInterface.InterfaceId => new("pkg", "M", "SampleInterface");
        static string IDamlInterface.PackageId => "pkg";
        static string IDamlInterface.PackageName => "test";
        static Version IDamlInterface.PackageVersion => new(0, 1, 0);
        static DamlTypeDescriptor IDamlType.DamlTypeId =>
            new(new Identifier("pkg", "M", "SampleInterface"), DamlTypeKind.Interface, "test");
    }

    private sealed record SampleView(string Tier) : IDamlRecord<SampleView>
    {
        public DamlRecord ToRecord() => DamlRecord.Create(new DamlField("tier", new DamlText(Tier)));

        public static SampleView FromRecord(DamlRecord record) =>
            new((record.GetField("tier") as DamlText)?.Value ?? string.Empty);

        public static DamlRecord __ReadDamlLfJson(JsonElement json, DamlLfJsonDecodeContext context) =>
            throw new NotSupportedException();
    }
}
