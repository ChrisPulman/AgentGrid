// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Core.Wire;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks private profile persistence, literal executable paths and invalid replacement preservation.</summary>
internal sealed class CliProfileStoreTests
{
    /// <summary>The registry file name.</summary>
    private const string Registry = "cli-profiles.json";

    /// <summary>A fixture profile name.</summary>
    private const string ProfileName = "Local reviewer";

    /// <summary>A fixture command name.</summary>
    private const string Command = "review-agent";

    /// <summary>Profiles survive restarts and empty replacements remove saved choices.</summary>
    /// <returns>The persistence assertions.</returns>
    [Test]
    internal async Task PreservesReviewedDefinitions()
    {
        using var folder = new TestFolder();
        var store = new CliProfileStore(folder.Path);
        await Assert.That(store.Load()).IsEmpty();
        var executable = Path.Combine(folder.Path, "my agent.exe");
        store.Save([new(ProfileName, executable, ["--model", "review", string.Empty])]);
        var profiles = new CliProfileStore(folder.Path).Load();
        await Assert.That(profiles).HasSingleItem();
        await Assert.That(profiles[0].Name).IsEqualTo(ProfileName);
        await Assert.That(profiles[0].Executable).IsEqualTo(executable);
        await Assert.That(profiles[0].Arguments).IsEquivalentTo(["--model", "review", string.Empty]);
        store.Save([]);
        await Assert.That(store.Load()).IsEmpty();
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var permissions = File.GetUnixFileMode(Path.Combine(folder.Path, Registry));
        await Assert.That(permissions & (UnixFileMode.GroupRead | UnixFileMode.OtherRead)).IsEqualTo(UnixFileMode.None);
    }

    /// <summary>Rejects inline execution while leaving the previous profile intact.</summary>
    /// <param name="executable">The invalid executable expression.</param>
    /// <returns>The refusal checks.</returns>
    [Test]
    [Arguments("agent --model review")]
    [Arguments("agent;echo bad")]
    [Arguments("agent|other")]
    [Arguments("$(agent)")]
    [Arguments("agent\nother")]
    [Arguments("../agent")]
    [Arguments("--agent")]
    [Arguments(" agent")]
    internal async Task RejectsExecutableExpressions(string executable)
    {
        using var folder = new TestFolder();
        var store = new CliProfileStore(folder.Path);
        store.Save([new(ProfileName, Command, [])]);
        await Assert.That(() => store.Save([new(ProfileName, executable, [])])).Throws<ArgumentException>();
        await Assert.That(store.Load()[0].Executable).IsEqualTo(Command);
    }

    /// <summary>Rejects duplicate identities, controls and oversized fields before writing.</summary>
    /// <returns>The validation assertions.</returns>
    [Test]
    internal async Task RejectsInvalidReplacement()
    {
        const int maximumName = 80;
        const int maximumArguments = 32;
        using var folder = new TestFolder();
        var store = new CliProfileStore(folder.Path);
        var profile = new CliProfile(ProfileName, Command, []);
        store.Save([profile]);
        await Assert.That(() => store.Save([profile, profile with { Name = ProfileName.ToUpperInvariant() }])).Throws<ArgumentException>();
        await Assert.That(() => store.Save([profile with { Name = new('x', maximumName + 1) }])).Throws<ArgumentException>();
        await Assert.That(() => store.Save([profile with { Name = "\tbad" }])).Throws<ArgumentException>();
        await Assert.That(() => store.Save([profile with { Arguments = ["bad\0argument"] }])).Throws<ArgumentException>();
        await Assert.That(() => store.Save([profile with { Arguments = new string[maximumArguments + 1] }])).Throws<ArgumentException>();
        await Assert.That(() => store.Save([profile with { Name = "\ud800" }])).Throws<ArgumentException>();
        await Assert.That(store.Load()[0].Name).IsEqualTo(ProfileName);
    }

    /// <summary>Existing corrupt records block replacements and remain recoverable.</summary>
    /// <param name="content">The corrupt saved data.</param>
    /// <returns>The corruption assertions.</returns>
    [Test]
    [Arguments("null")]
    [Arguments("{")]
    [Arguments("[{}]")]
    [Arguments("[{\"Name\":\"A\",\"Name\":\"B\",\"Executable\":\"agent\",\"Arguments\":[]}]")]
    [Arguments("[{\"Name\":\"A\",\"Executable\":\"agent\",\"Arguments\":[],\"Execute\":true}]")]
    internal async Task PreservesCorruptData(string content)
    {
        using var folder = new TestFolder();
        var store = new CliProfileStore(folder.Path);
        var path = Path.Combine(folder.Path, Registry);
        await File.WriteAllTextAsync(path, content);
        await Assert.That(() => store.Load()).Throws<IOException>();
        await Assert.That(() => store.Save([])).Throws<IOException>();
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(content);
    }
}
