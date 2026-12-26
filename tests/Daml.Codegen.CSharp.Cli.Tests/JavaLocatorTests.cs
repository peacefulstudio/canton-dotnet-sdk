// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using AwesomeAssertions;
using Xunit;

namespace Daml.Codegen.CSharp.Cli.Tests;

/// <summary>
/// The Java lookup of the <c>dpm codegen-cs</c> route: JAVA_HOME first, then PATH, over an
/// in-memory file system.
/// </summary>
public class JavaLocatorTests
{
    private static readonly string Java = OperatingSystem.IsWindows() ? "java.exe" : "java";
    private static readonly string JdkHome = Path.Combine(Path.GetTempPath(), "jdk home");
    private static readonly string StaleHome = Path.Combine(Path.GetTempPath(), "removed-jdk");
    private static readonly string PathDirectory = Path.Combine(Path.GetTempPath(), "usr-bin");
    private static readonly string OtherPathDirectory = Path.Combine(Path.GetTempPath(), "opt-bin");
    private static readonly string HomeJava = Path.Combine(JdkHome, "bin", Java);
    private static readonly string PathJava = Path.Combine(PathDirectory, Java);

    [Fact]
    public void Locate_a_valid_java_home_wins_over_java_on_path_silently()
    {
        var lookup = JavaLocator.Locate(JdkHome, PathDirectory, new HashSet<string> { HomeJava, PathJava }.Contains);

        lookup.Should().Be(new JavaLookup.Found(HomeJava, Warning: null));
    }

    [Fact]
    public void Locate_without_java_home_takes_the_first_java_on_path_silently()
    {
        var path = string.Join(Path.PathSeparator, OtherPathDirectory, PathDirectory);

        var lookup = JavaLocator.Locate(javaHome: null, path, new HashSet<string> { PathJava }.Contains);

        lookup.Should().Be(new JavaLookup.Found(PathJava, Warning: null));
    }

    [Fact]
    public void Locate_an_empty_java_home_counts_as_unset()
    {
        var lookup = JavaLocator.Locate(javaHome: "", PathDirectory, new HashSet<string> { PathJava }.Contains);

        lookup.Should().Be(new JavaLookup.Found(PathJava, Warning: null));
    }

    [Fact]
    public void Locate_a_java_home_without_java_falls_back_to_path_with_one_warning_naming_both()
    {
        var lookup = JavaLocator.Locate(StaleHome, PathDirectory, new HashSet<string> { PathJava }.Contains);

        var found = lookup.Should().BeOfType<JavaLookup.Found>().Subject;
        found.Executable.Should().Be(PathJava);
        found.Warning.Should().Be(
            $"JAVA_HOME is '{StaleHome}', which has no {Path.Combine("bin", Java)}; using '{PathJava}' from PATH instead.");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("stale")]
    public void Locate_without_any_java_names_both_places_the_jdk_floor_and_the_jdk_free_mode(string? javaHomeKind)
    {
        var javaHome = javaHomeKind is null ? null : StaleHome;

        var lookup = JavaLocator.Locate(javaHome, PathDirectory, _ => false);

        var error = lookup.Should().BeOfType<JavaLookup.NotFound>().Subject.Error;
        error.Should().Contain("JAVA_HOME");
        error.Should().Contain($"PATH has no {Java}");
        error.Should().Contain("JDK 17 or later");
        error.Should().Contain("<DamlCodegenMode>Standalone</DamlCodegenMode>");
        if (javaHome is not null)
        {
            error.Should().Contain(StaleHome);
        }
    }

    [Fact]
    public void Locate_on_windows_strips_the_quotes_cmd_accepts_around_a_path_entry()
    {
        var quotedDirectory = Path.Combine(Path.GetTempPath(), "Program Files", "Java", "bin");
        var windowsJava = Path.Combine(quotedDirectory, "java.exe");
        var path = string.Join(';', Path.Combine(Path.GetTempPath(), "windows"), $"\"{quotedDirectory}\"");

        var lookup = JavaLocator.Locate(javaHome: null, path, new HashSet<string> { windowsJava }.Contains, isWindows: true);

        lookup.Should().Be(new JavaLookup.Found(windowsJava, Warning: null));
    }

    [Fact]
    public void Locate_on_windows_strips_the_quotes_around_java_home()
    {
        var javaHome = Path.Combine(Path.GetTempPath(), "Program Files", "Java", "jdk-17");
        var windowsJava = Path.Combine(javaHome, "bin", "java.exe");

        var lookup = JavaLocator.Locate($"\"{javaHome}\"", path: null, new HashSet<string> { windowsJava }.Contains, isWindows: true);

        lookup.Should().Be(new JavaLookup.Found(windowsJava, Warning: null));
    }
}
