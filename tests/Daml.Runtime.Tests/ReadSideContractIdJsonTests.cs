// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Text.Json;
using AwesomeAssertions;
using Daml.Runtime.Contracts;
using Daml.Runtime.Data;
using Xunit;

namespace Daml.Runtime.Tests;

public class ReadSideContractIdJsonTests
{
    private static readonly Identifier Template = new("pkg", "Module", "Template");

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ArchivedEvent_read_with_a_blank_contract_id_throws_the_records_own_ArgumentException(string contractId)
    {
        var json = JsonSerializer.Serialize(new ArchivedEvent("event-1", "cid-1", Template, []))
            .Replace("\"cid-1\"", $"\"{contractId}\"");

        var read = () => JsonSerializer.Deserialize<ArchivedEvent>(json);

        read.Should().Throw<ArgumentException>().WithParameterName("ContractId");
    }

    [Fact]
    public void CreatedEvent_read_with_a_blank_contract_id_throws_the_records_own_ArgumentException()
    {
        var json = JsonSerializer.Serialize(
                new CreatedEvent("event-1", "cid-1", Template, DamlRecord.Create(), [], [], [], null))
            .Replace("\"cid-1\"", "\" \"");

        var read = () => JsonSerializer.Deserialize<CreatedEvent>(json);

        read.Should().Throw<ArgumentException>().WithParameterName("ContractId");
    }
}
