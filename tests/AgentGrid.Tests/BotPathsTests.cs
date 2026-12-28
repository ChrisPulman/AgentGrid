// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks caller isolation around retained workspaces, descendants and linked aliases.</summary>
internal sealed class BotPathsTests
{
    /// <summary>Child file name.</summary>
    private const string FileName = "file.txt";

    /// <summary>The owning credential hash.</summary>
    private static readonly string _owner = Secrets.Hash(Secrets.CreateToken());

    /// <summary>The other paired caller.</summary>
    private static readonly string _other = Secrets.Hash(Secrets.CreateToken());

    /// <summary>Protects older checkouts after the history window rolls over.</summary>
    /// <returns>The owner and caller checks.</returns>
    [Test]
    internal async Task ProtectsOlderCheckouts()
    {
        using var folder = new TestFolder();
        var registry = Registry(folder.Path, Path.Combine(folder.Path, "recent"), true);
        var id = registry.Load()[0].Definition.Id;
        var expired = Path.Combine(folder.Path, $"agentgrid-bot-{id:N}-{Guid.NewGuid():N}", FileName);
        await Assert.That(() => BotPaths.Require(registry, _other, expired)).Throws<UnauthorizedAccessException>();
        BotPaths.Require(registry, _owner, expired);
    }

    /// <summary>Retained run paths remain protected after revocation or completion.</summary>
    /// <param name="revoked">Whether future invocations have been disabled.</param>
    /// <returns>The caller and path checks.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    internal async Task ProtectsRetainedRootsAndChildren(bool revoked)
    {
        using var folder = new TestFolder();
        var workspace = Directory.CreateDirectory(Path.Combine(folder.Path, "workspace")).FullName;
        var registry = Registry(folder.Path, workspace, revoked);
        var child = Path.Combine(workspace, "new", FileName);
        await Assert.That(() => BotPaths.Require(registry, _other, workspace)).Throws<UnauthorizedAccessException>();
        await Assert.That(() => BotPaths.Require(registry, _other, child)).Throws<UnauthorizedAccessException>();
        await Assert.That(() => BotPaths.Require(registry, string.Empty, child)).Throws<UnauthorizedAccessException>();
        BotPaths.Require(registry, _owner, workspace);
        BotPaths.Require(registry, _owner, child);
        BotPaths.Require(registry, _other, $"{workspace}-sibling");
        BotPaths.Require(registry, _other, string.Empty);
    }

    /// <summary>Both links into a bot workspace and links out of a protected root retain ownership checks.</summary>
    /// <returns>The linked path checks.</returns>
    [Test]
    internal async Task ResolvesAliasesWithoutLosingLiteralOwnership()
    {
        using var folder = new TestFolder();
        var workspace = Directory.CreateDirectory(Path.Combine(folder.Path, "workspace")).FullName;
        var elsewhere = Directory.CreateDirectory(Path.Combine(folder.Path, "elsewhere")).FullName;
        var incoming = Path.Combine(folder.Path, "alias");
        var outgoing = Path.Combine(workspace, "linked");
        var registry = Registry(folder.Path, workspace, false);
        try
        {
            _ = Directory.CreateSymbolicLink(incoming, workspace);
            _ = Directory.CreateSymbolicLink(outgoing, elsewhere);
        }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows())
        {
            Skip.When(true, "Creating symbolic links requires Windows developer mode or administrator rights.");
        }

        try
        {
            var aliasChild = Path.Combine(incoming, "new", FileName);
            var outwardChild = Path.Combine(outgoing, "new", FileName);
            await Assert.That(() => BotPaths.Require(registry, _other, aliasChild)).Throws<UnauthorizedAccessException>();
            await Assert.That(() => BotPaths.Require(registry, _other, outwardChild)).Throws<UnauthorizedAccessException>();
            BotPaths.Require(registry, _owner, aliasChild);
            BotPaths.Require(registry, _owner, outwardChild);
        }
        finally
        {
            if (new DirectoryInfo(incoming).LinkTarget is not null)
            {
                Directory.Delete(incoming);
            }

            if (new DirectoryInfo(outgoing).LinkTarget is not null)
            {
                Directory.Delete(outgoing);
            }
        }
    }

    /// <summary>Creates an approved identity with one retained workspace.</summary>
    /// <param name="profile">Private host profile.</param>
    /// <param name="workspace">Retained bot run path.</param>
    /// <param name="revoked">Whether the bot has been revoked.</param>
    /// <returns>The populated registry.</returns>
    private static BotRegistry Registry(string profile, string workspace, bool revoked)
    {
        var host = Guid.NewGuid();
        var project = new ProjectInfo(Guid.NewGuid(), "Project", string.Empty, [new(host, workspace)]);
        var agent = new NodeProfile(host, "agent", "Test agent", string.Empty, string.Empty, PermissionLevel.ReadOnly, string.Empty, string.Empty);
        var definition = new BotDefinition(Guid.NewGuid(), "Helper", string.Empty, "Read files", project, agent, false, [], null);
        var run = new BotRun(definition.Id, Guid.NewGuid(), TimeProvider.System.GetUtcNow(), _owner, workspace, "Completed", false);
        var registry = new BotRegistry(profile);
        registry.Save([new(_owner, definition, revoked, [run])]);
        return registry;
    }
}
