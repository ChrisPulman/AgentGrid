// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Bundles;
using AgentGrid.Engine.Drivers;
using AgentGrid.Engine.Projects;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises owner-approved local plugin lifecycle without a provider installation.</summary>
internal sealed class BundleTests
{
    /// <summary>The temporary owner storage folder.</summary>
    private const string OwnerFolder = "owner";

    /// <summary>The first release.</summary>
    private const string FirstVersion = "1.0.0";

    /// <summary>The second release.</summary>
    private const string SecondVersion = "2.0.0";

    /// <summary>The shared bundle name.</summary>
    private const string BundleName = "review";

    /// <summary>The provider MCP configuration file.</summary>
    private const string McpFile = ".mcp.json";

    /// <summary>The sample skill file.</summary>
    private const string SkillFile = "skills/review/SKILL.md";

    /// <summary>The inert skill contents.</summary>
    private const string SkillText = "Reviewed skill";

    /// <summary>Malformed input cannot be reviewed as an approved bundle.</summary>
    /// <param name="document">The malformed document.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("{}")]
    [Arguments("null")]
    [Arguments("{broken")]
    internal async Task MalformedDocumentsAreRefused(string document)
    {
        using var folder = new TestFolder();
        var file = Path.Combine(folder.Path, "invalid.json");
        await File.WriteAllTextAsync(file, document);
        await Assert.That(() => BundleStore.Review(file)).Throws<InvalidDataException>();
    }

    /// <summary>Only locally supplied directories become provider arguments.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DriverReceivesApprovedPluginDirectories()
    {
        var request = new RunRequest(Guid.NewGuid(), "claude", "Claude", string.Empty, string.Empty, PermissionLevel.Supervised, string.Empty, string.Empty, "Review", string.Empty, Guid.NewGuid(), 0)
        {
            BundleDirectories = ["approved plugin folder"],
        };
        var arguments = ClaudeDriver.CreateArguments(request);
        var index = arguments.IndexOf("--plugin-dir");
        await Assert.That(index).IsGreaterThanOrEqualTo(0);
        await Assert.That(arguments[index + 1]).IsEqualTo("approved plugin folder");
    }

    /// <summary>A valid local MCP declaration is retained without executing it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AvailableServerIsPrepared()
    {
        using var folder = new TestFolder();
        var store = new BundleStore(Path.Combine(folder.Path, OwnerFolder));
        var command = Environment.ProcessPath!.Replace('\\', '/');
        var mcp = $$$$"""{"mcpServers":{"local":{"command":"{{{{command}}}}","args":[]}}}""";
        var file = WriteBundle(folder.Path, FirstVersion, new() { [McpFile] = mcp });
        store.Install(folder.Path, file, BundleStore.Review(file).Digest, false);
        await Assert.That(store.Prepare(folder.Path, AgentKind.Claude, PermissionLevel.Full).Length).IsEqualTo(1);
    }

    /// <summary>System temp aliases must work while an owner folder redirected by the project remains invalid.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task StorageRejectsUserLinks()
    {
        using var folder = new TestFolder();
        var storage = Path.Combine(folder.Path, OwnerFolder);
        var store = new BundleStore(storage);
        await Assert.That(store.Prepare(folder.Path, AgentKind.Claude, PermissionLevel.Supervised)).IsEmpty();
        var other = Directory.CreateDirectory(Path.Combine(folder.Path, "untrusted"));
        if (OperatingSystem.IsWindows())
        {
            var start = new ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                ArgumentList = { "/d", "/c", "mklink", "/J", storage, other.FullName },
            };
            var result = await ToolProcess.RunAsync(start, CancellationToken.None);
            await Assert.That(result.Code).IsEqualTo(0);
        }
        else
        {
            _ = Directory.CreateSymbolicLink(storage, other.FullName);
        }

        await Assert.That(() => store.Prepare(folder.Path, AgentKind.Claude, PermissionLevel.Supervised)).Throws<InvalidDataException>();
    }

    /// <summary>Install, update, rollback and disable retain reviewed revisions and unrelated settings.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LifecyclePreservesConfiguration()
    {
        using var folder = new TestFolder();
        var store = new BundleStore(Path.Combine(folder.Path, OwnerFolder));
        var settings = Path.Combine(folder.Path, McpFile);
        await File.WriteAllTextAsync(settings, "existing user configuration");
        var first = WriteBundle(folder.Path, FirstVersion);
        var old = BundleStore.Review(first).Digest;
        store.Install(folder.Path, first, old, false);
        var plugin = store.Prepare(folder.Path, AgentKind.Claude, PermissionLevel.Supervised);
        await Assert.That(plugin.Length).IsEqualTo(1);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(plugin[0], "skills", BundleName, "SKILL.md"))).IsEqualTo(SkillText);
        var second = WriteBundle(folder.Path, SecondVersion);
        var current = BundleStore.Review(second).Digest;
        store.Install(folder.Path, second, current, true);
        await Assert.That(Entries(store, folder.Path)[0].Bundle.Version).IsEqualTo(SecondVersion);
        store.Change(folder.Path, BundleName, old, true);
        await Assert.That(Entries(store, folder.Path)[0].Bundle.Version).IsEqualTo(FirstVersion);
        store.Change(folder.Path, BundleName, old, false);
        await Assert.That(store.Prepare(folder.Path, AgentKind.Codex, PermissionLevel.ReadOnly).Length).IsEqualTo(0);
        await Assert.That(await File.ReadAllTextAsync(settings)).IsEqualTo("existing user configuration");
        await Assert.That(Entries(store, Path.Combine(folder.Path, "another-project")).Length).IsEqualTo(0);
    }

    /// <summary>Only the exact owner-reviewed bytes can be enabled.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ApprovalAndOperationMustMatch()
    {
        using var folder = new TestFolder();
        var store = new BundleStore(Path.Combine(folder.Path, OwnerFolder));
        var file = WriteBundle(folder.Path, FirstVersion);
        var digest = BundleStore.Review(file).Digest;
        await Assert.That(() => store.Install(folder.Path, file, "yes", false)).Throws<InvalidOperationException>();
        await Assert.That(() => store.Install(folder.Path, file, digest, true)).Throws<InvalidOperationException>();
        store.Install(folder.Path, file, digest, false);
        await Assert.That(() => store.Install(folder.Path, file, digest, false)).Throws<InvalidOperationException>();
        await Assert.That(() => store.Change(folder.Path, BundleName, digest, true)).Throws<InvalidOperationException>();
        await File.AppendAllTextAsync(file, " ");
        await Assert.That(() => store.Install(folder.Path, file, digest, true)).Throws<InvalidOperationException>();
        await Assert.That(Entries(store, folder.Path)[0].State.Current).IsEqualTo(digest);
    }

    /// <summary>Compatibility and permission are checked before dispatch.</summary>
    /// <param name="kind">The selected agent.</param>
    /// <param name="permission">Its run permission.</param>
    /// <param name="cloud">Whether it runs remotely.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(AgentKind.Codex, PermissionLevel.Full, false)]
    [Arguments(AgentKind.Claude, PermissionLevel.ReadOnly, false)]
    [Arguments(AgentKind.Claude, PermissionLevel.Full, true)]
    internal async Task UnsupportedDispatchIsRefused(AgentKind kind, PermissionLevel permission, bool cloud)
    {
        using var folder = new TestFolder();
        var store = new BundleStore(Path.Combine(folder.Path, OwnerFolder));
        var file = WriteBundle(folder.Path, FirstVersion);
        store.Install(folder.Path, file, BundleStore.Review(file).Digest, false);
        await Assert.That(() => store.Prepare(folder.Path, kind, permission, cloud)).Throws<InvalidOperationException>();
    }

    /// <summary>Missing MCP programs block dispatch without running the program.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MissingServerIsRefused()
    {
        using var folder = new TestFolder();
        var store = new BundleStore(Path.Combine(folder.Path, OwnerFolder));
        var file = WriteBundle(folder.Path, FirstVersion, new() { [McpFile] = """{"mcpServers":{"missing":{"command":"missing"}}}""" });
        store.Install(folder.Path, file, BundleStore.Review(file).Digest, false);
        await Assert.That(() => store.Prepare(folder.Path, AgentKind.Claude, PermissionLevel.Full)).Throws<InvalidOperationException>();
    }

    /// <summary>A present local command cannot disguise unsupported remote server configuration.</summary>
    /// <param name="field">The remote transport setting.</param>
    /// <param name="value">Its JSON value.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("type", "\"http\"")]
    [Arguments("url", "\"https://example.invalid\"")]
    internal async Task RemoteServersAreRefused(string field, string value)
    {
        using var folder = new TestFolder();
        var store = new BundleStore(Path.Combine(folder.Path, OwnerFolder));
        var command = Environment.ProcessPath!.Replace('\\', '/');
        var mcp = $$$$"""{"mcpServers":{"remote":{"command":"{{{{command}}}}","{{{{field}}}}":{{{{value}}}}}}}""";
        var file = WriteBundle(folder.Path, FirstVersion, new() { [McpFile] = mcp });
        store.Install(folder.Path, file, BundleStore.Review(file).Digest, false);
        await Assert.That(() => store.Prepare(folder.Path, AgentKind.Claude, PermissionLevel.Full)).Throws<InvalidOperationException>();
    }

    /// <summary>Local changes block dispatch and update, while disable remains available for recovery.</summary>
    /// <param name="extra">Whether the change adds a file.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task LocalChangesFailClosed(bool extra)
    {
        using var folder = new TestFolder();
        var store = new BundleStore(Path.Combine(folder.Path, OwnerFolder));
        var file = WriteBundle(folder.Path, FirstVersion);
        var digest = BundleStore.Review(file).Digest;
        store.Install(folder.Path, file, digest, false);
        var plugin = store.Prepare(folder.Path, AgentKind.Claude, PermissionLevel.Full)[0];
        await File.WriteAllTextAsync(Path.Combine(plugin, extra ? "extra.txt" : SkillFile), "unapproved");
        await Assert.That(() => store.Prepare(folder.Path, AgentKind.Claude, PermissionLevel.Full)).Throws<InvalidDataException>();
        await Assert.That(() => store.Install(folder.Path, file, digest, true)).Throws<InvalidDataException>();
        store.Change(folder.Path, BundleName, digest, false);
        await Assert.That(store.Prepare(folder.Path, AgentKind.Claude, PermissionLevel.Full).Length).IsEqualTo(0);
    }

    /// <summary>Portable paths cannot escape the plugin snapshot or introduce hooks.</summary>
    /// <param name="name">The unsupported file path.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("../outside")]
    [Arguments("/root")]
    [Arguments("skills/../SKILL.md")]
    [Arguments("skills/review/other.txt")]
    [Arguments("hooks/hooks.json")]
    [Arguments("skills\\review\\SKILL.md")]
    internal async Task UnsafeFilesAreRefused(string name)
    {
        using var folder = new TestFolder();
        var file = WriteBundle(folder.Path, FirstVersion, new() { [name] = "unexpected" });
        await Assert.That(() => BundleStore.Review(file)).Throws<InvalidDataException>();
    }

    /// <summary>Review exposes metadata and actual content before approval and performs no installation.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CommandReviewShowsConsentDetails()
    {
        using var folder = new TestFolder();
        var file = WriteBundle(folder.Path, FirstVersion);
        await using var output = new StringWriter();
        var store = new BundleStore(Path.Combine(folder.Path, OwnerFolder));
        await Assert.That(await BundleCommand.RunAsync(["review", file], output, store)).IsEqualTo(0);
        await Assert.That(output.ToString()).Contains("https://example.org/review");
        await Assert.That(output.ToString()).Contains("Supervised");
        await Assert.That(output.ToString()).Contains("local Claude Code");
        await Assert.That(output.ToString()).Contains(SkillText);
        await Assert.That(output.ToString()).Contains(BundleStore.Review(file).Digest);
    }

    /// <summary>Materializes the installed state without changing storage.</summary>
    /// <param name="store">The temporary owner store.</param>
    /// <param name="project">The project binding.</param>
    /// <returns>The installed entries.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (CapabilityBundle Bundle, BundleState State)[] Entries(BundleStore store, string project) => [.. store.List(project)];

    /// <summary>Writes an inert test bundle.</summary>
    /// <param name="folder">The temporary folder.</param>
    /// <param name="version">The revision.</param>
    /// <param name="extra">Additional plugin files.</param>
    /// <returns>The bundle file.</returns>
    private static string WriteBundle(string folder, string version, Dictionary<string, string>? extra = null)
    {
        var files = extra ?? [];
        files[".claude-plugin/plugin.json"] = $$"""{"name":"{{BundleName}}","version":"{{version}}"}""";
        files[SkillFile] = SkillText;
        var bundle = new CapabilityBundle { Id = BundleName, Origin = "https://example.org/review", Version = version, Permission = PermissionLevel.Supervised, Files = files };
        var path = Path.Combine(folder, $"bundle-{version}.json");
        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(bundle, BundleJsonContext.Default.CapabilityBundle));
        return path;
    }
}
