// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Drivers;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests how newer versions of agents are found in what package managers write. No test starts one.</summary>
internal sealed class AgentUpdateTests
{
    /// <summary>The version of the installed agent.</summary>
    private const string Installed = "0.180.0";

    /// <summary>The version that the package manager offers.</summary>
    private const string Newer = "0.181.2";

    /// <summary>The identifier of the agent.</summary>
    private const string Id = "OpenAI.Codex";

    /// <summary>What winget writes on an English computer.</summary>
    private const string English = """
        Name       Id           Version Available Source
        -------------------------------------------------
        Codex CLI  OpenAI.Codex 0.180.0 0.181.2   winget
        """;

    /// <summary>What it writes when there is nothing newer. The column is missing then.</summary>
    private const string UpToDate = """
        Name       Id           Version Source
        ---------------------------------------
        Codex CLI  OpenAI.Codex 0.180.0 winget
        """;

    /// <summary>What it writes on a German computer.</summary>
    private const string German = """
        Name       ID           Version Verfügbar Quelle
        -------------------------------------------------
        Codex CLI  OpenAI.Codex 0.180.0 0.181.2   winget
        1 Aktualisierungen verfügbar.
        """;

    /// <summary>What it writes on a Japanese computer, after the signs that turn while it works.</summary>
    private const string Japanese = "\r   - \r   \\ \r名前       ID           バージョン 利用可能 ソース\r\n----\r\nCodex CLI  OpenAI.Codex 0.180.0    0.181.2  winget\r\n";

    /// <summary>What it writes when the agent is installed twice.</summary>
    private const string Twice = """
        Name             Id           Version Available Source
        -------------------------------------------------------
        Codex CLI 0.9.0  OpenAI.Codex 0.9.0   0.181.2   winget
        Codex CLI        OpenAI.Codex 0.180.0 0.181.2   winget
        """;

    /// <summary>What it writes when the older one of two is the one without an offer.</summary>
    private const string TwiceWithOneOffer = """
        Name       Id           Version Available Source
        -------------------------------------------------
        Codex CLI  OpenAI.Codex 0.180.0           winget
        Codex CLI  OpenAI.Codex 0.170.0 0.181.2   winget
        """;

    /// <summary>What it writes when the window is too narrow.</summary>
    private const string Truncated = """
        Name                                Id        Version Available Source
        -----------------------------------------------------------------------
        A command line for the Codex agent  OpenAI.C… 0.180.0 0.181.2   winget
        """;

    /// <summary>What it writes for a maker who puts a letter before the number.</summary>
    private const string Lettered = """
        Name       Id           Version  Available Source
        --------------------------------------------------
        Codex CLI  OpenAI.Codex v0.180.0 v0.181.2  winget
        """;

    /// <summary>What it writes when it does not know the agent.</summary>
    private const string Missing = "No installed package found matching input criteria.";

    /// <summary>The newer version is found in the table of winget, whatever the language of the computer.</summary>
    /// <param name="text">The table.</param>
    /// <param name="version">The version of the agent.</param>
    /// <param name="expected">The newer version, or an empty string.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(English, Installed, Newer)]
    [Arguments(German, Installed, Newer)]
    [Arguments(Japanese, Installed, Newer)]
    [Arguments(Twice, Installed, Newer)]
    [Arguments(Twice, "0.9.0", Newer)]
    [Arguments(Lettered, Installed, Newer)]
    [Arguments(UpToDate, Installed, "")]
    [Arguments(TwiceWithOneOffer, Installed, "")]
    [Arguments(Truncated, Installed, "")]
    [Arguments(Missing, Installed, "")]
    [Arguments("", Installed, "")]
    internal async Task TableIsRead(string text, string version, string expected)
    {
        await Assert.That(AgentUpdates.Read(text, Id, version)).IsEqualTo(expected);
        await Assert.That(AgentUpdates.Read(text, Id.ToUpperInvariant(), version)).IsEqualTo(expected);
    }

    /// <summary>A version that is not newer is no news. An agent that was installed in another way has another version than the table says.</summary>
    /// <param name="version">The version of the agent.</param>
    /// <param name="offer">What the table offers.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(Installed, Installed)]
    [Arguments(Installed, "0.179.9")]
    [Arguments(Installed, "0.180.0-beta.1")]
    [Arguments(Installed, "Unknown")]
    [Arguments("0.175.0", Newer)]
    internal async Task OlderVersionIsNoNews(string version, string offer) =>
        await Assert.That(AgentUpdates.Read($"Codex CLI  {Id} {Installed} {offer} winget", Id, version)).IsEmpty();

    /// <summary>The answer of npm is only a version.</summary>
    /// <param name="text">The answer.</param>
    /// <param name="expected">The newer version, or an empty string.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("0.181.2\n", Newer)]
    [Arguments("0.181.2\r\n", Newer)]
    [Arguments("npm notice\n0.181.2\n", Newer)]
    [Arguments("0.180.0\n", "")]
    [Arguments("0.99.0\n", "")]
    [Arguments("npm error code E404\n", "")]
    [Arguments("", "")]
    internal async Task AnswerOfNpmIsRead(string text, string expected) => await Assert.That(AgentUpdates.Read(text, string.Empty, Installed)).IsEqualTo(expected);

    /// <summary>The number is found in what agents and package managers write.</summary>
    /// <param name="text">The text.</param>
    /// <param name="expected">The version.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("codex-cli 0.180.0\n", Installed)]
    [Arguments("0.180.0 (An agent)", Installed)]
    [Arguments("Agent 0.180.0.\nCommit 1234", Installed)]
    [Arguments("v0.180.0", Installed)]
    [Arguments("version 2 of 3", "")]
    [Arguments("very odd", "")]
    internal async Task VersionIsFound(string text, string expected) => await Assert.That(AgentVersion.Parse(text)).IsEqualTo(expected);

    /// <summary>An agent in the folder of npm is updated by npm, and npm is asked about it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AgentOfNpmIsUpdatedByNpm()
    {
        using var folder = new TestFolder();
        var package = AgentPackages.Find(AgentKind.Codex)!;
        var path = Path.Combine(folder.Path, "npm", "codex.cmd");
        if (!OperatingSystem.IsWindows())
        {
            // On other systems the program is a link into the package.
            var target = Path.Combine(Directory.CreateDirectory(Path.Combine(folder.Path, "lib/node_modules/@openai/codex/bin")).FullName, "codex.js");
            await File.WriteAllTextAsync(target, string.Empty);
            path = Path.Combine(folder.Path, "codex");
            _ = File.CreateSymbolicLink(path, target);
        }

        var question = AgentUpdates.CreateQuestion(package, path, static name => $"found {name}")!.Value;
        await Assert.That(question.Start.FileName).IsEqualTo("found npm");
        await Assert.That(question.Start.ArgumentList).IsEquivalentTo(["view", "@openai/codex", "version"]);
        await Assert.That(question.Marker).IsEmpty();
        await Assert.That(question.Command).IsEqualTo("npm install -g @openai/codex@latest");
    }

    /// <summary>Another agent is updated by the package manager of Windows. Other systems have none that AgentGrid knows.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OtherAgentIsUpdatedByWinget()
    {
        var package = AgentPackages.Find(AgentKind.Codex)!;
        var question = AgentUpdates.CreateQuestion(package, Path.Combine("home", "bin", "codex.exe"), static name => $"found {name}");
        await Assert.That(question is not null).IsEqualTo(OperatingSystem.IsWindows());
        if (question is not { } found)
        {
            return;
        }

        await Assert.That(found.Start.FileName).IsEqualTo("found winget");
        await Assert.That(string.Join(' ', found.Start.ArgumentList)).IsEqualTo($"list --id {Id} --exact --source winget --disable-interactivity");
        await Assert.That(found.Marker).IsEqualTo(Id);
        await Assert.That(found.Command).IsEqualTo($"winget upgrade --id {Id} --exact");
    }

    /// <summary>Nobody is asked when the package manager is missing, the maker publishes no package, or the version is not known.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NobodyIsAskedWithoutAPackage()
    {
        var path = Path.Combine("home", "npm", "agent");
        await Assert.That(AgentUpdates.CreateQuestion(AgentPackages.Find(AgentKind.Codex)!, path, static _ => null) is null).IsTrue();
        await Assert.That(AgentUpdates.CreateQuestion(AgentPackages.Find(AgentKind.Grok)!, path, static name => name) is null).IsTrue();
        await Assert.That(await AgentUpdates.FindAsync(Create(AgentKind.Codex, path), string.Empty, CancellationToken.None)).IsEqualTo(AgentUpdate.None);
        await Assert.That(await AgentUpdates.FindAsync(Create(AgentKind.Grok, path), Installed, CancellationToken.None)).IsEqualTo(AgentUpdate.None);
        await Assert.That(await AgentUpdates.FindAsync(Create(AgentKind.Other, path), Installed, CancellationToken.None)).IsEqualTo(AgentUpdate.None);
    }

    /// <summary>Describes an agent.</summary>
    /// <param name="kind">The product.</param>
    /// <param name="path">Where it is.</param>
    /// <returns>The agent.</returns>
    private static AgentSpec Create(AgentKind kind, string path) => new("id", kind, "Agent", path, new Dictionary<string, string>());
}
