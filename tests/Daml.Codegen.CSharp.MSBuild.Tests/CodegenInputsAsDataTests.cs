// Copyright 2026 Peaceful Studio OÜ
// SPDX-License-Identifier: Apache-2.0

using Daml.Codegen.MSBuild.TestSupport;
using System.Text;
using AwesomeAssertions;
using Xunit;

namespace Daml.Codegen.CSharp.MSBuild.Tests;

[Collection("MSBuild")]
public class CodegenInputsAsDataTests : IDisposable
{
    private const string BundleDigest = "sha256:9d056e899e4d1ff071d2b438785650a1e81bdd6c26f613e42d3afd1081211432";
    private const string StandaloneMode = "Standalone";
    private const string DpmMode = "Dpm";
    private const string GenerateBindings = "--target DamlGenerateBindings --verbosity minimal";

    private readonly MsBuildIntegrationFixture _fx;
    private readonly string _rootDir;
    private readonly string _projectDir;
    private readonly string _toolsDir;

    public CodegenInputsAsDataTests(MsBuildIntegrationFixture fx)
    {
        _fx = fx;
        _rootDir = Path.Combine(Path.GetTempPath(), $"msbuild-inputs-as-data-{Guid.NewGuid():N}");
        _projectDir = Path.Combine(_rootDir, "consumer project");
        _toolsDir = Path.Combine(_rootDir, "fake-tools");
        Directory.CreateDirectory(_projectDir);
        _fx.SeedFakeToolsDir(_toolsDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_rootDir, recursive: true); }
        catch (IOException ex) { Console.Error.WriteLine($"[MSBuild test cleanup] Could not delete temp dir {_rootDir}: {ex.Message}"); }
        catch (UnauthorizedAccessException ex) { Console.Error.WriteLine($"[MSBuild test cleanup] Could not delete temp dir {_rootDir}: {ex.Message}"); }
        GC.SuppressFinalize(this);
    }

    public static TheoryData<string, string> ModesAndOrdinaryDarFileNames() =>
        ForEachMode(["spaced name é ü.dar", "apostrophe's.dar"]);

    public static TheoryData<string, string> ModesAndShellSyntaxDarFileNames()
    {
        var fileNames = new List<string>
        {
            "amp&mkdir PROBE_AMP&x.dar",
            "percent%PATH%x.dar",
            "semi;mkdir PROBE_SEMI;x.dar",
            "caret^x.dar",
        };
        if (!OperatingSystem.IsWindows())
        {
            fileNames.AddRange(
            [
                "subst$(mkdir PROBE_SUBST).dar",
                "tick`mkdir PROBE_TICK`.dar",
                "break\"; mkdir PROBE_QUOTE; echo \".dar",
                "pipe|mkdir PROBE_PIPE.dar",
                "variable$HOME.dar",
            ]);
        }
        return ForEachMode(fileNames);
    }

    public static TheoryData<string> BatchFileTools() =>
    [
        "tool.cmd",
        "tool.bat",
        "TOOL.CMD",
        "TOOL.BAT",
        "Tool.Cmd",
        "Tool.Bat",
        "\"quoted dir/tool.cmd\"",
        "\"quoted dir/TOOL.BAT\" --flag",
        "tool.cmd. ",
    ];

    private static TheoryData<string, string> ForEachMode(IEnumerable<string> fileNames)
    {
        var data = new TheoryData<string, string>();
        foreach (var mode in new[] { StandaloneMode, DpmMode })
        {
            foreach (var fileName in fileNames)
            {
                data.Add(mode, fileName);
            }
        }
        return data;
    }

    private static string MsBuildLiteral(string text)
    {
        var escaped = new StringBuilder();
        foreach (var character in text)
        {
            if ("%*?@$();'".Contains(character))
            {
                escaped.Append('%').Append(((int)character).ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            }
            else
            {
                escaped.Append(character);
            }
        }
        return escaped.ToString();
    }

    private IReadOnlyDictionary<string, string?>? EnvironmentFor(string mode) =>
        mode == DpmMode
            ? new Dictionary<string, string?> { ["PATH"] = MsBuildProcessRunner.BuildPath(_toolsDir) }
            : null;

    private string WriteProject(
        string mode,
        string darPath,
        string? generatedDir = null,
        string? damlNamespace = null,
        string? damlCodegenTool = null,
        string? damlCodegenEmitterTool = null) =>
        ConsumerProjectWriter.Write(_projectDir, _fx.PropsFile, _fx.TargetsFile,
            generatedDir: generatedDir is null ? null : MsBuildLiteral(generatedDir),
            darPaths: [MsBuildLiteral(darPath)],
            damlCodegenMode: mode,
            damlCodegenBundleDigest: mode == DpmMode ? BundleDigest : null,
            damlNamespace: damlNamespace,
            damlCodegenTool: damlCodegenTool,
            damlCodegenEmitterTool: damlCodegenEmitterTool);

    private string CopyDarAs(string fileName)
    {
        var directory = Path.Combine(_rootDir, "dars with spaces");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, fileName);
        File.Copy(_fx.FixtureDar, path);
        return path;
    }

    private string[] ProbeArtifacts() =>
        Directory.GetFileSystemEntries(_rootDir, "PROBE_*", SearchOption.AllDirectories);

    private string GeneratedDirectory() => Path.Combine(_projectDir, "generated output") + Path.DirectorySeparatorChar;

    [Theory]
    [MemberData(nameof(ModesAndOrdinaryDarFileNames))]
    public void DamlGenerateBindings_passes_an_ordinary_dar_file_name_to_the_tools_literally(string mode, string darFileName) =>
        AssertDarFileNameReachesTheToolsLiterally(mode, darFileName);

    [Theory]
    [MemberData(nameof(ModesAndShellSyntaxDarFileNames))]
    public void DamlGenerateBindings_passes_a_dar_file_name_holding_shell_syntax_to_the_tools_as_data(string mode, string darFileName) =>
        AssertDarFileNameReachesTheToolsLiterally(mode, darFileName);

    private void AssertDarFileNameReachesTheToolsLiterally(string mode, string darFileName)
    {
        var generated = GeneratedDirectory();
        WriteProject(mode, CopyDarAs(darFileName), generatedDir: generated);

        var (exit, stdout, stderr) = MsBuildProcessRunner.RunDotnetBuild(_projectDir, GenerateBindings, EnvironmentFor(mode));

        ProbeArtifacts().Should().BeEmpty("a file name is data, so no command text inside it may run");
        exit.Should().Be(0, $"the tools must receive the literal path of the DAR.\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
        Directory.GetFiles(generated, "*.cs", SearchOption.AllDirectories).Should().NotBeEmpty();
    }

    [Theory]
    [MemberData(nameof(BatchFileTools))]
    public void DamlGenerateBindings_refuses_a_codegen_tool_that_is_a_batch_file(string tool)
    {
        var generated = GeneratedDirectory();
        WriteProject(StandaloneMode, _fx.FixtureDar, generatedDir: generated, damlCodegenTool: tool);

        var (exit, stdout, stderr) = MsBuildProcessRunner.RunDotnetBuild(_projectDir, GenerateBindings);

        exit.Should().NotBe(0, $"cmd.exe would re-parse the arguments of a batch file.\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
        (stdout + stderr).Should().Contain("error DAML0009");
        Directory.GetFiles(_projectDir, "*.binpb", SearchOption.AllDirectories).Should().BeEmpty();
    }

    [Theory]
    [MemberData(nameof(BatchFileTools))]
    public void DamlGenerateBindings_refuses_an_emitter_tool_that_is_a_batch_file(string tool)
    {
        var generated = GeneratedDirectory();
        WriteProject(StandaloneMode, _fx.FixtureDar, generatedDir: generated, damlCodegenEmitterTool: tool);

        var (exit, stdout, stderr) = MsBuildProcessRunner.RunDotnetBuild(_projectDir, GenerateBindings);

        exit.Should().NotBe(0, $"cmd.exe would re-parse the arguments of a batch file.\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
        (stdout + stderr).Should().Contain("error DAML0009");
        Directory.GetFiles(generated, "*.cs", SearchOption.AllDirectories).Should().BeEmpty();
    }

    [Theory]
    [InlineData(StandaloneMode)]
    [InlineData(DpmMode)]
    public void DamlGenerateBindings_writes_to_a_generated_directory_whose_name_is_shell_active_text(string mode)
    {
        var generated = Path.Combine(_projectDir, "out put é", OperatingSystem.IsWindows() ? "a&mkdir PROBE_OUT&b" : "a$(mkdir PROBE_OUT)`mkdir PROBE_OUT_TICK`b");
        WriteProject(mode, _fx.FixtureDar, generatedDir: generated);

        var (exit, stdout, stderr) = MsBuildProcessRunner.RunDotnetBuild(_projectDir, GenerateBindings, EnvironmentFor(mode));

        ProbeArtifacts().Should().BeEmpty("an output directory is data, so no command text inside it may run");
        exit.Should().Be(0, $"the tools must write to the literal output directory.\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
        Directory.GetFiles(generated, "*.cs", SearchOption.AllDirectories).Should().NotBeEmpty();
    }

    [Theory]
    [InlineData(StandaloneMode)]
    [InlineData(DpmMode)]
    public void DamlGenerateBindings_refuses_a_namespace_that_is_not_dotted_identifiers_before_launching_any_tool(string mode)
    {
        var generated = GeneratedDirectory();
        WriteProject(mode, _fx.FixtureDar, generatedDir: generated,
            damlNamespace: "Acme\"; mkdir PROBE_NS; echo \"&mkdir PROBE_NS_AMP");

        var (exit, stdout, stderr) = MsBuildProcessRunner.RunDotnetBuild(_projectDir, GenerateBindings, EnvironmentFor(mode));

        exit.Should().NotBe(0, $"a namespace that is not a C# namespace must fail the build.\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
        (stdout + stderr).Should().Contain("error DAML0008");
        ProbeArtifacts().Should().BeEmpty("a namespace is data, so no command text inside it may run");
        Directory.GetFiles(_projectDir, "*.binpb", SearchOption.AllDirectories).Should().BeEmpty(
            "the build must fail before the decoder is launched");
        Directory.Exists(generated).Should().BeFalse("the build must fail before any tool writes output");
    }

    [Fact]
    public void DamlGenerateBindings_standalone_passes_a_valid_namespace_to_the_emitter()
    {
        var generated = GeneratedDirectory();
        WriteProject(StandaloneMode, _fx.FixtureDar, generatedDir: generated, damlNamespace: "Acme.Ledger");

        var (exit, stdout, stderr) = MsBuildProcessRunner.RunDotnetBuild(_projectDir, GenerateBindings);

        exit.Should().Be(0, $"build must succeed.\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
        Directory.GetFiles(generated, "*.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText)
            .Should().Contain(source => source.Contains("namespace Acme.Ledger."),
                "the namespace prefix must reach the emitter as one argument");
    }

    [Fact]
    public void DamlGenerateBindings_standalone_runs_a_custom_tool_installed_under_a_path_with_spaces()
    {
        var toolsDirectory = Path.Combine(_rootDir, "tool install", "tools with spaces");
        CopyDirectory(Path.Combine(_fx.AdapterProjectDirectory, "tools", "net10.0"), toolsDirectory);
        var generated = GeneratedDirectory();
        WriteProject(StandaloneMode, _fx.FixtureDar, generatedDir: generated,
            damlCodegenTool: $"dotnet \"{Path.Combine(toolsDirectory, "Daml.Codegen.DarParser.Cli.dll")}\"",
            damlCodegenEmitterTool: $"dotnet \"{Path.Combine(toolsDirectory, "Daml.Codegen.CSharp.Cli.dll")}\"");

        var (exit, stdout, stderr) = MsBuildProcessRunner.RunDotnetBuild(_projectDir, GenerateBindings);

        exit.Should().Be(0, $"a quoted tool path with spaces must keep working.\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
        Directory.GetFiles(generated, "*.cs", SearchOption.AllDirectories).Should().NotBeEmpty();
    }

    [Fact]
    public void DamlGenerateBindings_standalone_does_not_run_the_emitter_when_the_decoder_fails()
    {
        var generated = GeneratedDirectory();
        WriteProject(StandaloneMode, Path.Combine(_rootDir, "missing.dar"), generatedDir: generated);

        var (exit, stdout, stderr) = MsBuildProcessRunner.RunDotnetBuild(_projectDir, GenerateBindings);

        exit.Should().NotBe(0);
        (stdout + stderr).Should().Contain("Daml code generation failed with exit code");
        Directory.Exists(generated).Should().BeTrue("the generated directory is created before the tools run");
        Directory.GetFiles(generated, "*.cs", SearchOption.AllDirectories).Should().BeEmpty(
            "the emitter must not run on a decoder failure");
    }

    [Fact]
    public void DamlGenerateBindings_reports_a_tool_that_cannot_be_started()
    {
        WriteProject(StandaloneMode, _fx.FixtureDar, generatedDir: GeneratedDirectory(),
            damlCodegenTool: "daml-no-such-tool-on-path");

        var (exit, stdout, stderr) = MsBuildProcessRunner.RunDotnetBuild(_projectDir, GenerateBindings);

        exit.Should().NotBe(0);
        (stdout + stderr).Should().Contain("daml-no-such-tool-on-path",
            "the failure must name the tool that could not be started");
    }

    [Fact]
    public void DamlProject_builds_a_daml_project_whose_directory_name_is_shell_active_text()
    {
        var directoryName = OperatingSystem.IsWindows() ? "daml&mkdir PROBE_PROJECT&x" : "daml$(mkdir PROBE_PROJECT)`mkdir PROBE_PROJECT_TICK`";
        var damlDirectory = Path.Combine(_projectDir, directoryName);
        Directory.CreateDirectory(damlDirectory);
        File.WriteAllText(Path.Combine(damlDirectory, "daml.yaml"), "name: fake\n");
        File.WriteAllText(Path.Combine(damlDirectory, "Main.daml"), "module Main where\n");
        ConsumerProjectWriter.Write(_projectDir, _fx.PropsFile, _fx.TargetsFile,
            damlProjects: [new DamlProjectItem(MsBuildLiteral(directoryName))],
            damlCodegenMode: DpmMode, damlCodegenBundleDigest: BundleDigest);
        var environment = new Dictionary<string, string?>
        {
            ["PATH"] = MsBuildProcessRunner.BuildPath(_toolsDir),
            ["FAKE_DPM_BUILD_DAR"] = _fx.FixtureDar,
        };

        var (exit, stdout, stderr) = MsBuildProcessRunner.RunDotnetBuild(_projectDir, "--target BeforeBuild --verbosity minimal", environment);

        ProbeArtifacts().Should().BeEmpty("a Daml project directory name is data, so no command text inside it may run");
        exit.Should().Be(0, $"dpm build must receive the literal output path.\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        }
    }
}
