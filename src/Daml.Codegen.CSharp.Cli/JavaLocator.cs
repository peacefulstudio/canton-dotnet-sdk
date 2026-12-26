// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

namespace Daml.Codegen.CSharp.Cli;

internal abstract record JavaLookup
{
    internal sealed record Found(string Executable, string? Warning) : JavaLookup;

    internal sealed record NotFound(string Error) : JavaLookup;
}

internal static class JavaLocator
{
    internal static JavaLookup Locate() =>
        Locate(Environment.GetEnvironmentVariable("JAVA_HOME"), Environment.GetEnvironmentVariable("PATH"), File.Exists);

    internal static JavaLookup Locate(string? javaHome, string? path, Func<string, bool> fileExists) =>
        Locate(javaHome, path, fileExists, OperatingSystem.IsWindows());

    internal static JavaLookup Locate(string? javaHome, string? path, Func<string, bool> fileExists, bool isWindows)
    {
        var javaExecutableName = isWindows ? "java.exe" : "java";
        var pathSeparator = isWindows ? ';' : ':';
        string Unquoted(string entry) => isWindows ? entry.Trim('"') : entry;
        javaHome = javaHome is null ? null : Unquoted(javaHome);
        var javaUnderHome = Path.Combine("bin", javaExecutableName);
        var hasJavaHome = !string.IsNullOrEmpty(javaHome);
        if (hasJavaHome)
        {
            var homeJava = Path.Combine(javaHome!, javaUnderHome);
            if (fileExists(homeJava))
            {
                return new JavaLookup.Found(homeJava, Warning: null);
            }
        }

        var pathJava = (path ?? string.Empty)
            .Split(pathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(Unquoted)
            .Where(directory => directory.Length > 0)
            .Select(directory => Path.Combine(directory, javaExecutableName))
            .FirstOrDefault(fileExists);

        if (pathJava is not null)
        {
            var warning = hasJavaHome
                ? $"JAVA_HOME is '{javaHome}', which has no {javaUnderHome}; using '{pathJava}' from PATH instead."
                : null;
            return new JavaLookup.Found(pathJava, warning);
        }

        var javaHomeState = hasJavaHome ? $"is '{javaHome}', which has no {javaUnderHome}" : "is not set";
        return new JavaLookup.NotFound(
            $"No Java found: JAVA_HOME {javaHomeState}, and PATH has no {javaExecutableName}. "
            + "dpm codegen-cs runs its decoder on a JDK 17 or later: set JAVA_HOME to one, or put its bin directory on PATH. "
            + "To generate without a JDK, use the Standalone mode of the Daml.Codegen.CSharp.MSBuild package "
            + "(<DamlCodegenMode>Standalone</DamlCodegenMode>).");
    }
}
