// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AwesomeAssertions;
using Canton.Ledger.Rest.Client.Raw;
using Xunit;

#pragma warning disable CANTONREST001

namespace Canton.Ledger.Rest.Client.Tests;

public sealed class JoseServiceApiTests
{
    private const string ServedTwoKeys =
        """{"keys":[{"kty":"OKP","crv":"Ed25519","x":"a"},{"kty":"EC","crv":"P-256","x":"b","y":"c"}]}""";

    [Fact]
    public async Task GetJwks_requests_the_synchronizer_and_party_path()
    {
        var (api, transport) = RestApiFactory.Build<IJoseServiceApi>();
        transport.WithResponse(HttpStatusCode.OK, ServedTwoKeys);

        await api.GetJwks("global-domain::1220aa", "alice::1220bb", TestContext.Current.CancellationToken);

        transport.LastRequest!.Method.Should().Be(HttpMethod.Get);
        transport.LastRequest.RequestUri!.AbsolutePath.Should().Be(
            "/v2/jose/jwks/synchronizer/global-domain%3A%3A1220aa/party/alice%3A%3A1220bb");
    }

    [Fact]
    public async Task GetJwks_decodes_each_served_key_object_as_its_JSON_text()
    {
        var (api, transport) = RestApiFactory.Build<IJoseServiceApi>();
        transport.WithResponse(HttpStatusCode.OK, ServedTwoKeys);

        var response = await api.GetJwks("sync::a", "alice::b", TestContext.Current.CancellationToken);

        var keys = response.Keys.ToList();
        keys.Should().HaveCount(2);
        JsonNode.DeepEquals(JsonNode.Parse(keys[0]), JsonNode.Parse("""{"kty":"OKP","crv":"Ed25519","x":"a"}"""))
            .Should().BeTrue();
        JsonNode.DeepEquals(JsonNode.Parse(keys[1]), JsonNode.Parse("""{"kty":"EC","crv":"P-256","x":"b","y":"c"}"""))
            .Should().BeTrue();
    }

    [Fact]
    public async Task GetJwks_decodes_an_empty_keys_array_as_no_keys()
    {
        var (api, transport) = RestApiFactory.Build<IJoseServiceApi>();
        transport.WithResponse(HttpStatusCode.OK, """{"keys":[]}""");

        var response = await api.GetJwks("sync::a", "alice::b", TestContext.Current.CancellationToken);

        response.Keys.Should().BeEmpty();
    }

    [Fact]
    public void GetJwksResponse_reads_a_key_served_as_a_string_as_that_string()
    {
        var response = JsonSerializer.Deserialize<GetJwksResponse>(
            """{"keys":["{\"kty\":\"OKP\"}"]}""", RestRefitSettings.SerializerOptions);

        response!.Keys.Should().Equal("""{"kty":"OKP"}""");
    }

    [Fact]
    public void GetJwksResponse_writes_each_key_JSON_text_back_as_the_object_the_participant_serves()
    {
        var response = new GetJwksResponse { Keys = ["""{"kty":"OKP","crv":"Ed25519","x":"a"}"""] };

        var written = JsonSerializer.Serialize(response, RestRefitSettings.SerializerOptions);

        JsonNode.DeepEquals(JsonNode.Parse(written), JsonNode.Parse("""{"keys":[{"kty":"OKP","crv":"Ed25519","x":"a"}]}"""))
            .Should().BeTrue();
    }

    [Fact]
    public void GetJwksResponse_round_trips_the_served_body()
    {
        var response = JsonSerializer.Deserialize<GetJwksResponse>(ServedTwoKeys, RestRefitSettings.SerializerOptions);

        var written = JsonSerializer.Serialize(response, RestRefitSettings.SerializerOptions);

        JsonNode.DeepEquals(JsonNode.Parse(written), JsonNode.Parse(ServedTwoKeys)).Should().BeTrue();
    }

    [Theory]
    [InlineData("""{"keys":[1]}""")]
    [InlineData("""{"keys":[[]]}""")]
    [InlineData("""{"keys":{}}""")]
    public void GetJwksResponse_rejects_a_keys_member_that_is_not_an_array_of_objects_or_strings(string body)
    {
        var act = () => JsonSerializer.Deserialize<GetJwksResponse>(body, RestRefitSettings.SerializerOptions);

        act.Should().Throw<JsonException>();
    }

    [Fact]
    public void GetJwksResponse_keys_property_carries_no_converter_in_the_generated_file()
    {
        var keys = typeof(GetJwksResponse).GetProperty(nameof(GetJwksResponse.Keys))!;

        keys.GetCustomAttribute<JsonConverterAttribute>().Should().BeNull(
            "the reshape lives in WireJsonTextSites; a converter attribute in the generated file is a hand edit "
            + "that regeneration erases");
        typeof(GetJwksResponse).GetCustomAttribute<JsonConverterAttribute>().Should().BeNull();
    }

    [Fact]
    public void WireJsonTextSites_name_the_keys_property_of_GetJwksResponse_and_nothing_else()
    {
        WireJsonTextSites.ByOwner.Keys.Should().Equal(typeof(GetJwksResponse));
        WireJsonTextSites.ByOwner[typeof(GetJwksResponse)].Should().BeEquivalentTo(["keys"]);
    }

    [Fact]
    public void WireJsonTextSites_name_a_string_collection_property_that_still_exists()
    {
        var property = typeof(GetJwksResponse)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .SingleOrDefault(candidate => candidate.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name == "keys");

        property.Should().NotBeNull("GetJwksResponse must still declare a property named 'keys'");
        property.PropertyType.Should().Be<ICollection<string>>();
    }
}
