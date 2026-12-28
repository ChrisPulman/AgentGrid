// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Core.Contracts;
using AgentGrid.Node;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks authenticated worktree creation, explicit retry and host refusal.</summary>
internal sealed class TaskWorktreeTests
{
    /// <summary>The create operation.</summary>
    private const string Create = "create";

    /// <summary>The request identity option.</summary>
    private const string Identity = "--id";

    /// <summary>The source folder option.</summary>
    private const string DirectoryOption = "--directory";

    /// <summary>The checkout option.</summary>
    private const string TargetOption = "--target";

    /// <summary>The host folder used in parser checks.</summary>
    private const string Source = "/source";

    /// <summary>The host target used in parser checks.</summary>
    private const string Target = "/target";

    /// <summary>The field identifying the machine response.</summary>
    private const string Type = "type";

    /// <summary>Retries preserve both checkout changes and subsequent source commits.</summary>
    /// <returns>The transport and Git assertions.</returns>
    [Test]
    internal async Task CreateAndReplayThroughTls()
    {
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode();
        var id = Guid.NewGuid();
        var target = $"{repository.Root}-cli";
        string[] args = [Create, Identity, id.ToString(), DirectoryOption, repository.Root, TargetOption, target];
        using var deadline = new CancellationTokenSource(Wait.Patience);
        await using var output = new StringWriter();
        await Assert.That(await TaskWorktree.RunAsync(node.Endpoint, args, output, deadline.Token)).IsEqualTo(0);
        using (var response = JsonDocument.Parse(output.ToString()))
        {
            await Assert.That(response.RootElement.GetProperty(Type).GetString()).IsEqualTo("worktree");
            await Assert.That(response.RootElement.GetProperty("text").GetString()).IsEqualTo(target);
        }

        var file = Path.Combine(target, TestRepository.FileName);
        const string uncommitted = "preserve checkout edits";
        await File.WriteAllTextAsync(file, uncommitted);
        repository.Write(TestRepository.FileName, "source advances");
        _ = await repository.CommitAsync("Source advanced", TestRepository.FileName);
        _ = output.GetStringBuilder().Clear();
        await Assert.That(await TaskWorktree.RunAsync(node.Endpoint, args, output, deadline.Token)).IsEqualTo(0);
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo(uncommitted);
        var command = TaskWorktree.Parse(args).Command;
        var refused = await repository.Service.RunAsync(command with { Text = string.Empty }, PermissionLevel.AutoEdit, deadline.Token);
        await Assert.That(refused.Problem).IsNotEmpty();
        _ = output.GetStringBuilder().Clear();
        args[2] = Guid.NewGuid().ToString();
        await Assert.That(await TaskWorktree.RunAsync(node.Endpoint, args, output, deadline.Token)).IsEqualTo(1);
        using var rejected = JsonDocument.Parse(output.ToString());
        await Assert.That(rejected.RootElement.GetProperty(Type).GetString()).IsEqualTo("refused");
        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo(uncommitted);
    }

    /// <summary>Copying a Git pointer cannot make an unrelated path an idempotent retry.</summary>
    /// <returns>The registered identity assertions.</returns>
    [Test]
    internal async Task RetryRequiresRegisteredIdentity()
    {
        using var repository = await TestRepository.CreateAsync();
        var target = $"{repository.Root}-registered";
        var id = Guid.NewGuid().ToString();
        var (_, command) = TaskWorktree.Parse([Create, Identity, id, DirectoryOption, repository.Root, TargetOption, target]);
        var created = await repository.Service.RunAsync(command, PermissionLevel.AutoEdit, CancellationToken.None);
        await Assert.That(created.Problem).IsEmpty();
        var impostor = $"{repository.Root}-impostor";
        _ = Directory.CreateDirectory(impostor);
        const string gitFile = ".git";
        File.Copy(Path.Combine(target, gitFile), Path.Combine(impostor, gitFile));
        var rejected = await repository.Service.RunAsync(command with { Target = impostor }, PermissionLevel.AutoEdit, CancellationToken.None);
        await Assert.That(rejected.Problem).IsNotEmpty();
        using var other = await TestRepository.CreateAsync();
        rejected = await other.Service.RunAsync(command with { Folder = other.Root }, PermissionLevel.AutoEdit, CancellationToken.None);
        await Assert.That(rejected.Problem).IsNotEmpty();
        await Assert.That(File.Exists(Path.Combine(target, TestRepository.FileName))).IsTrue();
    }

    /// <summary>Read-only hosts reject creation before any checkout is made.</summary>
    /// <returns>The host permission assertions.</returns>
    [Test]
    internal async Task HostPermissionIsPreserved()
    {
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode();
        node.Store.SaveSettings(node.Settings with { Limits = node.Settings.Limits with { MaxPermission = PermissionLevel.ReadOnly } });
        await node.RestartAsync();
        var target = $"{repository.Root}-denied";
        using var deadline = new CancellationTokenSource(Wait.Patience);
        await using var output = new StringWriter();
        string[] args = [Create, Identity, Guid.NewGuid().ToString(), DirectoryOption, repository.Root, TargetOption, target];
        await Assert.That(await TaskWorktree.RunAsync(node.Endpoint, args, output, deadline.Token)).IsEqualTo(1);
        using var response = JsonDocument.Parse(output.ToString());
        await Assert.That(response.RootElement.GetProperty(Type).GetString()).IsEqualTo("refused");
        await Assert.That(Directory.Exists(target)).IsFalse();
    }

    /// <summary>A caller that disconnects before submission cannot create a checkout.</summary>
    /// <returns>The cancellation assertions.</returns>
    [Test]
    internal async Task CancelledCallerDoesNotCreate()
    {
        using var repository = await TestRepository.CreateAsync();
        await using var node = new TestNode();
        var target = $"{repository.Root}-cancelled";
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        await using var output = new StringWriter();
        string[] args = [Create, Identity, Guid.NewGuid().ToString(), DirectoryOption, repository.Root, TargetOption, target];
        await Assert.That(() => TaskWorktree.RunAsync(node.Endpoint, args, output, stop.Token)).Throws<OperationCanceledException>();
        await Assert.That(Directory.Exists(target)).IsFalse();
    }

    /// <summary>Host paths can use a different platform and duplicate options never win silently.</summary>
    /// <returns>The parser assertions.</returns>
    [Test]
    internal async Task ExplicitArguments()
    {
        var id = Guid.NewGuid().ToString();
        var (_, command) = TaskWorktree.Parse([Create, Identity, id, DirectoryOption, "C:\\source", TargetOption, "C:\\target"]);
        await Assert.That(command.Action).IsEqualTo(ProjectAction.CreateWorktree);
        await Assert.That(command.Name).IsEqualTo($"agentgrid/branch-{Guid.Parse(id):N}");
        await Assert.That(command.Text).IsEqualTo(Guid.Parse(id).ToString("N"));
        await Assert.That(() => TaskWorktree.Parse([Create, Identity, id, DirectoryOption, Source, TargetOption, Target, Identity, id])).Throws<ArgumentException>();
        await Assert.That(() => TaskWorktree.Parse([Create, Identity, id, DirectoryOption, Source, TargetOption, "relative"])).Throws<ArgumentException>();
        await Assert.That(static () => TaskWorktree.Parse([Create, Identity, Guid.Empty.ToString(), DirectoryOption, Source, TargetOption, Target])).Throws<ArgumentException>();
        await Assert.That(() => TaskWorktree.Parse([Create, Identity, id, DirectoryOption, Source])).Throws<ArgumentException>();
    }
}
