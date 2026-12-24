// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Canton.Ledger.Testing.LiveConformance;
using Daml.Codegen.DarParser;
using Xunit;

namespace Canton.Ledger.Grpc.Client.Integration.Tests;

/// <summary>
/// Pins the Daml-LF version of the DARs the live target tests upload, so a fixture rebuilt at another
/// target cannot keep those tests green.
/// </summary>
public class LfTargetDarsTests
{
    [Fact]
    public async Task Lf22Path_is_a_dar_whose_main_package_is_Daml_LF_2_2()
    {
        var archive = await DarArchive.ReadAsync(LfTargetDars.Lf22Path, TestContext.Current.CancellationToken);

        archive.MainPackage.LfVersion.Should().Be("2.2");
    }

    [Fact]
    public async Task Lf24Path_is_a_dar_whose_main_package_is_Daml_LF_2_4()
    {
        var archive = await DarArchive.ReadAsync(LfTargetDars.Lf24Path, TestContext.Current.CancellationToken);

        archive.MainPackage.LfVersion.Should().Be("2.4");
    }
}
