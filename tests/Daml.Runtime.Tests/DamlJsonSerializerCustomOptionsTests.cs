// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using Daml.Runtime.Data;
using Daml.Runtime.Serialization;
using AwesomeAssertions;
using Xunit;

namespace Daml.Runtime.Tests;

public class DamlJsonSerializerCustomOptionsTests
{
    private static DamlValue SampleRecord() =>
        DamlRecord.Create(DamlField.Create("amount", new DamlInt64(7)));

    [Fact]
    public void Serialize_value_with_options_lacking_the_converter_writes_the_Daml_LF_shape()
    {
        var json = DamlJsonSerializer.Serialize(SampleRecord(), new JsonSerializerOptions());

        json.Should().Be("""{"amount":"7"}""");
    }

    [Fact]
    public void Serialize_value_and_record_overloads_agree_under_options_lacking_the_converter()
    {
        var options = new JsonSerializerOptions();
        var record = DamlRecord.Create(DamlField.Create("amount", new DamlInt64(7)));

        DamlJsonSerializer.Serialize((DamlValue)record, options)
            .Should().Be(DamlJsonSerializer.Serialize(record, options));
    }

    [Fact]
    public void Deserialize_with_options_lacking_the_converter_reads_the_Daml_LF_shape()
    {
        var value = DamlJsonSerializer.Deserialize("""{"amount":"7"}""", new JsonSerializerOptions());

        value.Should().Be(DamlRecord.Create(DamlField.Create("amount", new DamlInt64(7))));
    }

    [Fact]
    public void Serialize_value_keeps_the_caller_options_it_was_given()
    {
        var json = DamlJsonSerializer.Serialize(SampleRecord(), new JsonSerializerOptions { WriteIndented = true });

        json.Should().Contain("\n");
    }

    [Fact]
    public void Serialize_value_does_not_mutate_the_caller_options()
    {
        var options = new JsonSerializerOptions();

        DamlJsonSerializer.Serialize(SampleRecord(), options);
        DamlJsonSerializer.Deserialize("""{"amount":"7"}""", options);

        options.Converters.Should().BeEmpty();
        options.IsReadOnly.Should().BeFalse();
    }

    [Fact]
    public void Serialize_value_with_the_same_read_only_options_twice_gives_the_same_result()
    {
        var options = new JsonSerializerOptions();
        options.MakeReadOnly(populateMissingResolver: true);

        var first = DamlJsonSerializer.Serialize(SampleRecord(), options);
        var second = DamlJsonSerializer.Serialize(SampleRecord(), options);

        first.Should().Be("""{"amount":"7"}""");
        second.Should().Be(first);
    }

    [Fact]
    public void Serialize_value_with_options_that_already_register_the_converter_uses_them_as_given()
    {
        var options = new JsonSerializerOptions { Converters = { new DamlValueJsonConverter() } };

        var json = DamlJsonSerializer.Serialize(SampleRecord(), options);

        json.Should().Be("""{"amount":"7"}""");
        options.Converters.Should().HaveCount(1);
    }
}
