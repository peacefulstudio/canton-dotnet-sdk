// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Daml.Runtime.Commands;
using Daml.Runtime.Data;
using Xunit;

namespace Daml.Runtime.Tests;

public class DisclosedContractValidationTests
{
    private static readonly Identifier Template = new("pkg", "Module", "Template");

    private static DisclosedContract Disclosed() => new("cid-1", Template, new byte[] { 1, 2 });

    [Fact]
    public void Constructor_rejects_a_null_template_id()
    {
        var act = () => new DisclosedContract("cid-1", null!, new byte[] { 1 });

        act.Should().Throw<ArgumentNullException>().WithParameterName("TemplateId");
    }

    [Fact]
    public void With_expression_rejects_a_null_template_id()
    {
        var disclosed = Disclosed();

        var act = () => disclosed with { TemplateId = null! };

        act.Should().Throw<ArgumentNullException>().WithParameterName("TemplateId");
    }

    [Fact]
    public void Constructor_rejects_an_empty_blob()
    {
        var act = () => new DisclosedContract("cid-1", Template, ReadOnlyMemory<byte>.Empty);

        act.Should().Throw<ArgumentException>().WithParameterName("CreatedEventBlob");
    }

    [Fact]
    public void With_expression_rejects_an_empty_blob()
    {
        var disclosed = Disclosed();

        var act = () => disclosed with { CreatedEventBlob = ReadOnlyMemory<byte>.Empty };

        act.Should().Throw<ArgumentException>().WithParameterName("CreatedEventBlob");
    }

    [Fact]
    public void Constructor_keeps_a_non_empty_blob_and_the_template_id()
    {
        var disclosed = Disclosed();

        disclosed.TemplateId.Should().Be(Template);
        disclosed.CreatedEventBlob.ToArray().Should().Equal(1, 2);
    }
}
