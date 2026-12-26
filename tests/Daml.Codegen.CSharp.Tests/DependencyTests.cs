// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Codegen.CSharp.CodeGen;
using Daml.Codegen.Intermediate.Model;
using AwesomeAssertions;
using Xunit;

namespace Daml.Codegen.CSharp.Tests;

public class DependencyTests
{
    #region DarModel GetPackageById Tests

    [Fact]
    public void DarModel_GetPackageById_should_find_main_package()
    {
        var mainPackage = new DamlPackage
        {
            PackageId = "main-pkg-id",
            Name = "main",
            Version = new Version(1, 0, 0),
            LfVersion = "2.1",
            Modules = [],
        };

        var dar = new DarModel
        {
            MainPackage = mainPackage,
            Dependencies = []
        };

        var found = dar.GetPackageById("main-pkg-id");

        found.Should().Be(mainPackage);
    }

    [Fact]
    public void DarModel_GetPackageById_should_find_dependency_package()
    {
        var mainPackage = new DamlPackage
        {
            PackageId = "main-pkg-id",
            Name = "main",
            Version = new Version(1, 0, 0),
            LfVersion = "2.1",
            Modules = [],
        };

        var depPackage = new DamlPackage
        {
            PackageId = "dep-pkg-id",
            Name = "dependency",
            Version = new Version(2, 0, 0),
            LfVersion = "2.1",
            Modules = [],
        };

        var dar = new DarModel
        {
            MainPackage = mainPackage,
            Dependencies = [depPackage]
        };

        var found = dar.GetPackageById("dep-pkg-id");

        found.Should().Be(depPackage);
    }

    [Fact]
    public void DarModel_GetPackageById_should_return_null_for_unknown_id()
    {
        var mainPackage = new DamlPackage
        {
            PackageId = "main-pkg-id",
            Name = "main",
            Version = new Version(1, 0, 0),
            LfVersion = "2.1",
            Modules = [],
        };

        var dar = new DarModel
        {
            MainPackage = mainPackage,
            Dependencies = []
        };

        var found = dar.GetPackageById("unknown-id");

        found.Should().BeNull();
    }

    [Fact]
    public void DarModel_GetPackageById_should_resolve_on_the_concrete_type_without_recursing()
    {
        var mainPackage = new DamlPackage
        {
            PackageId = "main-pkg-id",
            Name = "main",
            Version = new Version(1, 0, 0),
            LfVersion = "2.1",
            Modules = [],
        };

        var depPackage = new DamlPackage
        {
            PackageId = "dep-pkg-id",
            Name = "dependency",
            Version = new Version(2, 0, 0),
            LfVersion = "2.1",
            Modules = [],
        };

        DarModel dar = new()
        {
            MainPackage = mainPackage,
            Dependencies = [depPackage]
        };

        dar.GetPackageById("main-pkg-id").Should().Be(mainPackage);
        dar.GetPackageById("dep-pkg-id").Should().Be(depPackage);
        dar.GetPackageById("unknown-id").Should().BeNull();
    }

    #endregion

}
