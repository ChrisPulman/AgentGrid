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

    /// <summary>The name of the program.</summary>
    private const string Token = "codex";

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
        await Assert.That(AgentUpdates.Read(text, Id, version) ?? string.Empty).IsEqualTo(expected);
        await Assert.That(AgentUpdates.Read(text, Id.ToUpperInvariant(), version) ?? string.Empty).IsEqualTo(expected);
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
        await Assert.That(AgentUpdates.Read($"Codex CLI  {Id} {Installed} {offer} winget", Id, version) ?? string.Empty).IsEmpty();

    /// <summary>Homebrew names both versions in one line, and a maker publishes a description or only the number.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OtherSourcesAreRead()
    {
        await Assert.That(AgentUpdates.Read($"codex ({Installed}) != {Newer}\n", Token, Installed)).IsEqualTo(Newer);
        await Assert.That(AgentUpdates.Read($"codex ({Installed}) < {Newer}\n", Token, Installed)).IsEqualTo(Newer);
        await Assert.That(AgentUpdates.ReadLatest($$"""{ "name": "codex", "version": "{{Newer}}", "bin": { "version": "9.9.9" } }""")).IsEqualTo(Newer);
        await Assert.That(AgentUpdates.ReadLatest($"v{Newer}\n")).IsEqualTo(Newer);
        await Assert.That(AgentUpdates.ReadLatest("{}")).IsEmpty();
        await Assert.That(AgentUpdates.ReadLatest("Not found")).IsEmpty();
    }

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

    /// <summary>An agent in the folder of npm is updated by npm. Without npm, the user only sees that it is out of date.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AgentOfNpmIsUpdatedByNpm()
    {
        using var folder = new TestFolder();
        var path = await CreateLinkAsync(folder, "npm/codex.cmd", "lib/node_modules/@openai/codex/bin/codex.js");
        var asked = new List<string>();
        var update = await FindAsync(AgentKind.Codex, path, asked);
        await Assert.That(update.Version).IsEqualTo(Newer);
        await Assert.That(update.Program).IsEqualTo("found npm");
        await Assert.That(update.Arguments).IsEqualTo("install -g @openai/codex@latest");
        await Assert.That(update.Command).IsEqualTo("npm install -g @openai/codex@latest");
        await Assert.That(asked).IsEquivalentTo(["https://registry.npmjs.org/@openai/codex/latest"]);

        update = await FindAsync(AgentKind.Codex, path, asked, canFind: false);
        await Assert.That(update).IsEqualTo(new(Newer, string.Empty));
    }

    /// <summary>Winget updates what it has installed. An agent from its maker's own installer updates itself, on every system.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AgentIsUpdatedWhereItCameFrom()
    {
        var asked = new List<string>();
        var path = Path.Combine("home", "bin", "codex.exe");
        if (OperatingSystem.IsWindows())
        {
            var offer = await FindAsync(AgentKind.Codex, path, asked, text: English);
            await Assert.That(asked).IsEquivalentTo([$"found winget list --id {Id} --exact --source winget --disable-interactivity"]);
            await Assert.That(offer.Version).IsEqualTo(Newer);
            await Assert.That(offer.Command).IsEqualTo($"winget upgrade --id {Id} --exact");
            await Assert.That(offer.Arguments).StartsWith($"upgrade --id {Id} --exact --source winget --silent ");

            // Winget may not have what its maker has already published.
            await Assert.That(await FindAsync(AgentKind.Codex, path, asked, text: UpToDate)).IsEqualTo(AgentUpdate.None);
        }

        var update = await FindAsync(AgentKind.Codex, path, asked, text: Missing);
        await Assert.That(update.Program).IsEqualTo(path);
        await Assert.That(update.Command).IsEqualTo("codex update");
        update = await FindAsync(AgentKind.OpenCode, Path.Combine("home", "opencode"), asked);
        await Assert.That(update.Command).IsEqualTo("opencode upgrade");

        // What belongs to an administrator is only shown.
        update = await FindAsync(AgentKind.Kiro, Path.Combine("home", "kiro-cli"), asked, canWrite: false);
        await Assert.That(update).IsEqualTo(new(Newer, string.Empty));
    }

    /// <summary>Homebrew updates what it has installed under its own name for it.</summary>
    /// <param name="folder">Where Homebrew keeps it.</param>
    /// <param name="command">The command.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("/opt/homebrew/Caskroom/codex/0.180.0/codex", "brew upgrade --cask codex")]
    [Arguments("/home/linuxbrew/.linuxbrew/Cellar/codex/0.180.0/bin/codex", "brew upgrade --formula codex")]
    internal async Task AgentOfHomebrewIsUpdatedByHomebrew(string folder, string command)
    {
        var asked = new List<string>();
        var update = await FindAsync(AgentKind.Codex, folder, asked, text: $"codex ({Installed}) != {Newer}");
        await Assert.That(update.Version).IsEqualTo(Newer);
        await Assert.That(update.Command).IsEqualTo(command);
        await Assert.That(asked).HasSingleItem();
        await Assert.That(asked[0]).StartsWith("found brew outdated --verbose --");
    }

    /// <summary>Nobody is asked about an agent that updates itself, that AgentGrid does not know, or without a version. Without a network, nobody knows.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task NobodyIsAskedWithoutAReason()
    {
        var asked = new List<string>();
        var path = Path.Combine("home", "agent");
        await Assert.That(await FindAsync(AgentKind.Muse, path, asked)).IsEqualTo(AgentUpdate.None);
        await Assert.That(await FindAsync(AgentKind.Other, path, asked)).IsEqualTo(AgentUpdate.None);
        await Assert.That(await AgentUpdates.FindAsync(Create(AgentKind.Codex, path), string.Empty, CancellationToken.None)).IsEqualTo(AgentUpdate.None);
        await Assert.That(asked).IsEmpty();

        var tools = new AgentUpdateTools(static _ => null, static (_, _) => Task.FromResult(string.Empty), static (_, _) => throw new HttpRequestException("No network."), static _ => true);
        await Assert.That(await AgentUpdates.FindAsync(Create(AgentKind.Grok, path), Installed, tools, CancellationToken.None)).IsEqualTo(AgentUpdate.None);
    }

    /// <summary>The system says whether the user may change a folder. On Windows only the updater finds out.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RightsOfTheUserCount()
    {
        using var folder = new TestFolder();
        await Assert.That(AgentUpdateTools.Local.CanWrite(folder.Path)).IsTrue();
        await Assert.That(AgentUpdateTools.Local.CanWrite(Path.Combine(folder.Path, "none"))).IsEqualTo(OperatingSystem.IsWindows());
    }

    /// <summary>Looks for a newer version without this machine and without a network.</summary>
    /// <param name="kind">The product.</param>
    /// <param name="path">Where it is.</param>
    /// <param name="asked">Receives the questions.</param>
    /// <param name="text">What the package managers write.</param>
    /// <param name="canFind">Whether there are package managers.</param>
    /// <param name="canWrite">Whether the user may change the program.</param>
    /// <returns>The newer version.</returns>
    private static Task<AgentUpdate> FindAsync(AgentKind kind, string path, List<string> asked, string text = "", bool canFind = true, bool canWrite = true)
    {
        var tools = new AgentUpdateTools(
            name => canFind ? $"found {name}" : null,
            (start, _) =>
            {
                asked.Add($"{start.FileName} {string.Join(' ', start.ArgumentList)}");
                return Task.FromResult(text);
            },
            (address, _) =>
            {
                asked.Add(address.AbsoluteUri);
                return Task.FromResult($$"""{"version":"{{Newer}}"}""");
            },
            _ => canWrite);
        return AgentUpdates.FindAsync(Create(kind, path), Installed, tools, CancellationToken.None);
    }

    /// <summary>Creates a program as npm does: a script on Windows, and a link into the package on other systems.</summary>
    /// <param name="folder">The folder.</param>
    /// <param name="script">The script.</param>
    /// <param name="target">The file in the package.</param>
    /// <returns>Where the program is.</returns>
    private static async Task<string> CreateLinkAsync(TestFolder folder, string script, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(folder.Path, script.Replace('/', Path.DirectorySeparatorChar));
        }

        var file = Path.Combine(folder.Path, target);
        _ = Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, string.Empty);
        var link = Path.Combine(folder.Path, Token);
        _ = File.CreateSymbolicLink(link, file);
        return link;
    }

    /// <summary>Describes an agent.</summary>
    /// <param name="kind">The product.</param>
    /// <param name="path">Where it is.</param>
    /// <returns>The agent.</returns>
    private static AgentSpec Create(AgentKind kind, string path) => new("id", kind, "Agent", path, new Dictionary<string, string>());
}
