// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Wire;
using AgentGrid.Engine.Terminals;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Verifies direct launch arguments and invalid executable profiles.</summary>
internal sealed class CliLaunchTests
{
    /// <summary>Test operation.</summary>
    private const string Create = "create";

    /// <summary>Test profile.</summary>
    private const string Name = "Agent";

    /// <summary>Arguments retain their exact boundaries without shell interpretation.</summary>
    /// <returns>The direct launch assertions.</returns>
    [Test]
    internal async Task PreservesReviewedArguments()
    {
        using var folder = new TestFolder();
        var executable = await ExecutableAsync(folder.Path);
        string[] arguments = ["--resume", "session with spaces", "$(touch example)", "& echo changed", string.Empty];
        var profile = new CliProfile("Custom agent", executable, arguments);
        var request = new TerminalRequest(Create) { Folder = folder.Path };
        var options = CliLaunch.Options(profile, request);
        await Assert.That(options.App).IsEqualTo(Path.GetFullPath(executable));
        await Assert.That(options.CommandLine).IsEquivalentTo(arguments, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(options.Cwd).IsEqualTo(folder.Path);
        await Assert.That(options.Cols).IsEqualTo(request.Columns);
        await Assert.That(options.Rows).IsEqualTo(request.Rows);
        arguments[0] = "changed";
        await Assert.That(options.CommandLine[0]).IsEqualTo("--resume");
    }

    /// <summary>A command field never becomes an implicit shell command.</summary>
    /// <param name="command">Malformed command or relative path.</param>
    /// <returns>The refusal assertion.</returns>
    [Test]
    [Arguments("agent --resume last")]
    [Arguments("agent;echo")]
    [Arguments("agent|other")]
    [Arguments("../agent")]
    [Arguments(".")]
    [Arguments("..")]
    internal async Task RejectsCommandExpressions(string command)
    {
        var profile = new CliProfile(Name, command, []);
        await Assert.That(() => CliLaunch.Options(profile, new(Create))).Throws<InvalidOperationException>();
    }

    /// <summary>Profile bounds and control characters are rejected before execution.</summary>
    /// <returns>The refusal assertions.</returns>
    [Test]
    internal async Task RejectsMalformedArgumentsAndMissingFiles()
    {
        using var folder = new TestFolder();
        var executable = await ExecutableAsync(folder.Path);
        var request = new TerminalRequest(Create) { Folder = folder.Path };
        const int excessive = 65;
        var profile = new CliProfile(Name, executable, ["line\ncommand"]);
        await Assert.That(() => CliLaunch.Options(profile, request)).Throws<InvalidOperationException>();
        profile = profile with { Arguments = new string[excessive] };
        await Assert.That(() => CliLaunch.Options(profile, request)).Throws<InvalidOperationException>();
        profile = profile with { Arguments = [], Executable = Path.Combine(folder.Path, "absent") };
        await Assert.That(() => CliLaunch.Options(profile, request)).Throws<InvalidOperationException>();
    }

    /// <summary>Windows shims cannot invoke an implicit interpreter.</summary>
    /// <returns>The platform refusal assertion.</returns>
    [Test]
    internal async Task RejectsUnsupportedFileTypes()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, "agent.cmd");
        await File.WriteAllTextAsync(path, "@echo off");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        await Assert.That(() => CliLaunch.Options(new(Name, path, []), new(Create))).Throws<InvalidOperationException>();
    }

    /// <summary>Creates a direct launch fixture without executing it.</summary>
    /// <param name="folder">Temporary folder.</param>
    /// <returns>A file with the platform's direct executable shape.</returns>
    private static async Task<string> ExecutableAsync(string folder)
    {
        var path = Path.Combine(folder, OperatingSystem.IsWindows() ? "agent.exe" : "agent");
        await File.WriteAllTextAsync(path, "#!/bin/sh\nexit 0\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return path;
    }
}
