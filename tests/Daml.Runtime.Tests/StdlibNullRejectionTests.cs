// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using AwesomeAssertions;
using Daml.Runtime.Stdlib;
using Xunit;

namespace Daml.Runtime.Tests;

public class StdlibNullRejectionTests
{
    [Fact]
    public void OptionalSome_rejects_a_null_value_at_construction()
    {
        var act = () => new Optional<string>.Some(null!);

        act.Should().Throw<ArgumentException>().WithParameterName("Value");
    }

    [Fact]
    public void OptionalSome_rejects_a_null_value_through_a_with_expression()
    {
        var some = new Optional<string>.Some("a");

        var act = () => some with { Value = null! };

        act.Should().Throw<ArgumentException>().WithParameterName("Value");
    }

    [Fact]
    public void OptionalSome_read_refuses_a_null_value_with_a_JsonException()
    {
        var act = () => JsonSerializer.Deserialize<Optional<string>>("""{"$case":"Some","Value":null}""");

        act.Should().Throw<JsonException>();
    }

    [Fact]
    public void EitherLeft_rejects_a_null_value_at_construction()
    {
        var act = () => new Either<string, string>.Left(null!);

        act.Should().Throw<ArgumentException>().WithParameterName("Value");
    }

    [Fact]
    public void EitherLeft_rejects_a_null_value_through_a_with_expression()
    {
        var left = new Either<string, string>.Left("a");

        var act = () => left with { Value = null! };

        act.Should().Throw<ArgumentException>().WithParameterName("Value");
    }

    [Fact]
    public void EitherRight_rejects_a_null_value_at_construction()
    {
        var act = () => new Either<string, string>.Right(null!);

        act.Should().Throw<ArgumentException>().WithParameterName("Value");
    }

    [Fact]
    public void EitherRight_rejects_a_null_value_through_a_with_expression()
    {
        var right = new Either<string, string>.Right("a");

        var act = () => right with { Value = null! };

        act.Should().Throw<ArgumentException>().WithParameterName("Value");
    }

    [Fact]
    public void Tuple2_rejects_a_null_first_component_at_construction()
    {
        var act = () => new Tuple2<string, string>(null!, "b");

        act.Should().Throw<ArgumentException>().WithParameterName("_1");
    }

    [Fact]
    public void Tuple2_rejects_a_null_second_component_at_construction()
    {
        var act = () => new Tuple2<string, string>("a", null!);

        act.Should().Throw<ArgumentException>().WithParameterName("_2");
    }

    [Fact]
    public void Tuple2_rejects_a_null_component_through_a_with_expression()
    {
        var tuple = new Tuple2<string, string>("a", "b");

        var act = () => tuple with { _2 = null! };

        act.Should().Throw<ArgumentException>().WithParameterName("_2");
    }

    [Fact]
    public void Tuple3_rejects_a_null_component_at_construction()
    {
        var first = () => new Tuple3<string, string, string>(null!, "b", "c");
        var second = () => new Tuple3<string, string, string>("a", null!, "c");
        var third = () => new Tuple3<string, string, string>("a", "b", null!);

        first.Should().Throw<ArgumentException>().WithParameterName("_1");
        second.Should().Throw<ArgumentException>().WithParameterName("_2");
        third.Should().Throw<ArgumentException>().WithParameterName("_3");
    }

    [Fact]
    public void Tuple3_rejects_a_null_component_through_a_with_expression()
    {
        var tuple = new Tuple3<string, string, string>("a", "b", "c");

        var act = () => tuple with { _3 = null! };

        act.Should().Throw<ArgumentException>().WithParameterName("_3");
    }

    [Fact]
    public void Tuple2_keeps_a_default_valued_value_type_component()
    {
        var tuple = new Tuple2<long, long>(0, 7);

        tuple._1.Should().Be(0L);
        tuple._2.Should().Be(7L);
    }
}
