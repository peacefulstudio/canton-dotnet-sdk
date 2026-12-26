// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Linq;
using System.Reflection;
using Daml.Runtime.Data;
using AwesomeAssertions;
using Xunit;

namespace Daml.Runtime.Tests;

/// <summary>
/// Tests for <see cref="DamlEntityAttribute"/> and <see cref="DamlPackageAttribute"/>, the
/// codegen-owned metadata that states the Daml identity of generated types and packages.
/// </summary>
public class DamlEntityAttributeTests
{
    [Fact]
    public void DamlEntityAttribute_keeps_the_three_names_it_is_given()
    {
        var attribute = new DamlEntityAttribute("aa11", "Holdings.Data", "Asset$u0027");

        attribute.PackageId.Should().Be("aa11");
        attribute.ModuleName.Should().Be("Holdings.Data");
        attribute.EntityName.Should().Be("Asset$u0027");
    }

    [Fact]
    public void DamlEntityAttribute_targets_classes_interfaces_and_enums_once_without_inheritance()
    {
        var usage = typeof(DamlEntityAttribute).GetCustomAttribute<AttributeUsageAttribute>();

        usage.Should().NotBeNull();
        usage!.ValidOn.Should().Be(AttributeTargets.Class | AttributeTargets.Interface | AttributeTargets.Enum);
        usage.AllowMultiple.Should().BeFalse();
        usage.Inherited.Should().BeFalse();
    }

    [Fact]
    public void DamlPackageAttribute_keeps_the_three_values_it_is_given()
    {
        var attribute = new DamlPackageAttribute("aa11", "holdings", "1.2.3.4");

        attribute.PackageId.Should().Be("aa11");
        attribute.PackageName.Should().Be("holdings");
        attribute.PackageVersion.Should().Be("1.2.3.4");
    }

    [Fact]
    public void DamlPackageAttribute_targets_assemblies_repeatably_without_inheritance()
    {
        var usage = typeof(DamlPackageAttribute).GetCustomAttribute<AttributeUsageAttribute>();

        usage.Should().NotBeNull();
        usage!.ValidOn.Should().Be(AttributeTargets.Assembly);
        usage.AllowMultiple.Should().BeTrue();
        usage.Inherited.Should().BeFalse();
    }

    [Fact]
    public void DamlEntityAttribute_is_on_the_35_generated_stdlib_types_and_states_their_real_packages()
    {
        var attributed = typeof(DamlEntityAttribute).Assembly.GetTypes()
            .Select(type => (Type: type, Attribute: type.GetCustomAttribute<DamlEntityAttribute>()))
            .Where(entry => entry.Attribute is not null)
            .ToList();

        attributed.Should().HaveCount(35);
        attributed.Should().OnlyContain(entry => entry.Type.Namespace == "Daml.Runtime.Stdlib");
        attributed.Should().OnlyContain(entry => entry.Attribute!.PackageId != new string('0', 64));
        attributed.Single(entry => entry.Type.Name == "Tuple4`4").Attribute.Should().BeEquivalentTo(
            new DamlEntityAttribute("5aee9b21b8e9a4c4975b5f4c4198e6e6e8469df49e2010820e792f393db870f4", "DA.Types", "Tuple4"));
        attributed.Single(entry => entry.Type.Name == "Validation`2").Attribute.Should().BeEquivalentTo(
            new DamlEntityAttribute("3cde94fe9be5c700fc1d9a8ad2277e2c1214609f8c52a5b4db77e466875b8cb7", "DA.Validation.Types", "Validation"));
    }

    [Theory]
    [InlineData(typeof(Daml.Runtime.Stdlib.Tuple2<,>))]
    [InlineData(typeof(Daml.Runtime.Stdlib.Tuple3<,,>))]
    [InlineData(typeof(Daml.Runtime.Stdlib.Either<,>))]
    [InlineData(typeof(Daml.Runtime.Stdlib.Optional<>))]
    [InlineData(typeof(Daml.Runtime.Stdlib.NonEmpty<>))]
    [InlineData(typeof(Daml.Runtime.Stdlib.Map<,>))]
    [InlineData(typeof(Daml.Runtime.Stdlib.Set<>))]
    [InlineData(typeof(Daml.Runtime.Stdlib.RelTime))]
    [InlineData(typeof(Daml.Runtime.Stdlib.DayOfWeek))]
    [InlineData(typeof(Daml.Runtime.Stdlib.Month))]
    public void DamlEntityAttribute_is_on_no_hand_written_stdlib_type(Type handWritten)
    {
        handWritten.GetCustomAttribute<DamlEntityAttribute>().Should().BeNull();
    }
}
