// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Text.Json;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Orchestration;
using AgentGrid.Engine.Projects;
using AgentGrid.Engine.Settings;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks bounded turn recovery against real repositories.</summary>
internal sealed class TurnCheckpointTests
{
    /// <summary>A retained transcript fragment.</summary>
    private const string RetainedConversation = "retained conversation";

    /// <summary>The agent's replacement text.</summary>
    private const string AgentChange = "agent change";

    /// <summary>An added file.</summary>
    private const string AddedFile = "added.txt";

    /// <summary>An unrelated user file.</summary>
    private const string UnrelatedFile = "unrelated.txt";

    /// <summary>A newly created file.</summary>
    private const string NewFile = "new.txt";

    /// <summary>A binary file.</summary>
    private const string BinaryFile = "binary.bin";

    /// <summary>A file excluded by Git ignore rules.</summary>
    private const string IgnoredFile = "ignored.txt";

    /// <summary>A checkpoint survives a fresh service and preserves unrelated changes and the index.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RestoresSelectedFilesAfterRestart()
    {
        using var repository = await TestRepository.CreateAsync();
        var original = await File.ReadAllBytesAsync(Path.Combine(repository.Root, TestRepository.FileName));
        var task = Guid.NewGuid();
        var id = await TurnCheckpoints.BeginAsync(repository.Root, task, RetainedConversation, CancellationToken.None);
        repository.Write(TestRepository.FileName, AgentChange);
        repository.Write(AddedFile, "agent addition");
        await TurnCheckpoints.CompleteAsync(repository.Root, id, CancellationToken.None);
        repository.Write(UnrelatedFile, "user edit");
        _ = await repository.GitAsync("add", UnrelatedFile);
        var index = await repository.GitAsync("diff", "--cached");
        var service = new ProjectService(() => repository.Root);
        var listed = await service.RunAsync(new(ProjectAction.ListCheckpoints, repository.Root) { Name = task.ToString() }, PermissionLevel.Full, CancellationToken.None);
        await Assert.That(listed.Checkpoints).HasSingleItem();
        await Assert.That(listed.Checkpoints[0].History).IsEmpty();
        var restore = new ProjectCommand(ProjectAction.RestoreCheckpoint, repository.Root) { Name = id.ToString(), Paths = [TestRepository.FileName, AddedFile] };
        var answer = await service.RunAsync(restore, PermissionLevel.Full, CancellationToken.None);
        await Assert.That(answer.Problem).IsEmpty();
        await Assert.That(answer.Checkpoints[0].History).IsEqualTo(RetainedConversation);
        await Assert.That(await File.ReadAllBytesAsync(Path.Combine(repository.Root, TestRepository.FileName))).IsEquivalentTo(original);
        await Assert.That(File.Exists(Path.Combine(repository.Root, AddedFile))).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(repository.Root, UnrelatedFile))).IsEqualTo("user edit");
        await Assert.That(await repository.GitAsync("diff", "--cached")).IsEqualTo(index);
    }

    /// <summary>One changed file refuses the entire selection before any file is written.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RefusesInterveningEditsAfterPreview()
    {
        using var repository = await TestRepository.CreateAsync();
        var id = await TurnCheckpoints.BeginAsync(repository.Root, Guid.NewGuid(), string.Empty, CancellationToken.None);
        repository.Write(TestRepository.FileName, AgentChange);
        repository.Write(NewFile, "agent addition");
        await TurnCheckpoints.CompleteAsync(repository.Root, id, CancellationToken.None);
        _ = await TurnCheckpoints.RestoreAsync(repository.Root, id, [TestRepository.FileName, NewFile], false, CancellationToken.None);
        repository.Write(NewFile, "user correction");
        var restore = new ProjectCommand(ProjectAction.RestoreCheckpoint, repository.Root) { Name = id.ToString(), Paths = [TestRepository.FileName, NewFile] };
        var answer = await repository.Service.RunAsync(restore, PermissionLevel.Full, CancellationToken.None);
        await Assert.That(answer.Problem).Contains("changed after");
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(repository.Root, TestRepository.FileName))).IsEqualTo(AgentChange);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(repository.Root, NewFile))).IsEqualTo("user correction");
    }

    /// <summary>Read only owners can preview but cannot apply recovery.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RespectsOwnerPermissions()
    {
        using var repository = await TestRepository.CreateAsync();
        var id = await TurnCheckpoints.BeginAsync(repository.Root, Guid.NewGuid(), string.Empty, CancellationToken.None);
        repository.Write(TestRepository.FileName, AgentChange);
        await TurnCheckpoints.CompleteAsync(repository.Root, id, CancellationToken.None);
        var command = new ProjectCommand(ProjectAction.PreviewCheckpoint, repository.Root) { Name = id.ToString(), Paths = [TestRepository.FileName] };
        var preview = await repository.Service.RunAsync(command, PermissionLevel.ReadOnly, CancellationToken.None);
        await Assert.That(preview.Problem).IsEmpty();
        await Assert.That(preview.Text).Contains("External side effects");
        var restore = await repository.Service.RunAsync(command with { Action = ProjectAction.RestoreCheckpoint }, PermissionLevel.ReadOnly, CancellationToken.None);
        await Assert.That(restore.Problem).Contains("read only");
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(repository.Root, TestRepository.FileName))).IsEqualTo(AgentChange);
    }

    /// <summary>Unsealed turns and another host's records are never restored.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RefusesIncompleteAndForeignHost()
    {
        using var repository = await TestRepository.CreateAsync();
        var task = Guid.NewGuid();
        var host = Guid.NewGuid();
        var id = await TurnCheckpoints.BeginAsync(repository.Root, task, string.Empty, CancellationToken.None, host);
        var command = new ProjectCommand(ProjectAction.RestoreCheckpoint, repository.Root) { Name = id.ToString() };
        var owner = new ProjectService(() => repository.Root, host);
        await Assert.That((await owner.RunAsync(command, PermissionLevel.Full, CancellationToken.None)).Problem).Contains("completed checkpoint");
        await TurnCheckpoints.CompleteAsync(repository.Root, id, CancellationToken.None);
        await Assert.That((await repository.Service.RunAsync(command, PermissionLevel.Full, CancellationToken.None)).Problem).Contains("completed checkpoint");
        await Assert.That(await TurnCheckpoints.ListAsync(repository.Root, task, CancellationToken.None)).IsEmpty();
    }

    /// <summary>Selected paths must be owned by the turn and cannot escape its root.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RefusesUnselectedPathsAndMissingRecord()
    {
        using var repository = await TestRepository.CreateAsync();
        var id = await TurnCheckpoints.BeginAsync(repository.Root, Guid.NewGuid(), string.Empty, CancellationToken.None);
        await TurnCheckpoints.CompleteAsync(repository.Root, id, CancellationToken.None);
        var command = new ProjectCommand(ProjectAction.RestoreCheckpoint, repository.Root) { Name = id.ToString(), Paths = ["../outside"] };
        await Assert.That((await repository.Service.RunAsync(command, PermissionLevel.Full, CancellationToken.None)).Problem).Contains("does not belong");
        await Assert.That((await repository.Service.RunAsync(command with { Name = Guid.NewGuid().ToString() }, PermissionLevel.Full, CancellationToken.None)).Problem).IsNotEmpty();
    }

    /// <summary>Large projects fail capture rather than pretending excluded bytes can be recovered.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsOversizeFiles()
    {
        using var repository = await TestRepository.CreateAsync();
        await File.WriteAllBytesAsync(Path.Combine(repository.Root, "large.bin"), new byte[TurnCheckpoints.MaxFileBytes + 1]);
        await Assert.That(async () => await TurnCheckpoints.BeginAsync(repository.Root, Guid.NewGuid(), string.Empty, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Deleted files return with their original binary bytes.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RestoresDeletedBinaryFile()
    {
        using var repository = await TestRepository.CreateAsync();
        byte[] content = [0, 1, 255, 0];
        await File.WriteAllBytesAsync(Path.Combine(repository.Root, BinaryFile), content);
        var id = await TurnCheckpoints.BeginAsync(repository.Root, Guid.NewGuid(), string.Empty, CancellationToken.None);
        File.Delete(Path.Combine(repository.Root, BinaryFile));
        await TurnCheckpoints.CompleteAsync(repository.Root, id, CancellationToken.None);
        _ = await TurnCheckpoints.RestoreAsync(repository.Root, id, [BinaryFile], true, CancellationToken.None);
        await Assert.That(await File.ReadAllBytesAsync(Path.Combine(repository.Root, BinaryFile))).IsEquivalentTo(content);
    }

    /// <summary>A busy host rejects recovery even when a caller bypasses the desktop guard.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RefusesBusyHost()
    {
        using var repository = await TestRepository.CreateAsync();
        var service = new ProjectService(() => repository.Root, isBusy: static () => true);
        var answer = await service.RunAsync(new(ProjectAction.RestoreCheckpoint, repository.Root) { Name = Guid.NewGuid().ToString() }, PermissionLevel.Full, CancellationToken.None);
        await Assert.That(answer.Problem).Contains("Stop all tasks");
    }

    /// <summary>Only selected paths return and ignored files stay untouched.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RestoresSubsetAndExcludesIgnoredFiles()
    {
        using var repository = await TestRepository.CreateAsync();
        repository.Write(".gitignore", "ignored.txt\n");
        repository.Write(IgnoredFile, "original ignored");
        var id = await TurnCheckpoints.BeginAsync(repository.Root, Guid.NewGuid(), string.Empty, CancellationToken.None);
        repository.Write(TestRepository.FileName, AgentChange);
        repository.Write(IgnoredFile, "external change");
        repository.Write("keep.txt", "retained addition");
        await TurnCheckpoints.CompleteAsync(repository.Root, id, CancellationToken.None);
        var preview = await TurnCheckpoints.RestoreAsync(repository.Root, id, [TestRepository.FileName], false, CancellationToken.None);
        await Assert.That(preview.Paths).DoesNotContain(IgnoredFile);
        _ = await TurnCheckpoints.RestoreAsync(repository.Root, id, [TestRepository.FileName], true, CancellationToken.None);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(repository.Root, IgnoredFile))).IsEqualTo("external change");
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(repository.Root, "keep.txt"))).IsEqualTo("retained addition");
    }

    /// <summary>The repository count limit removes the oldest checkpoint and keeps recent ones.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RetainsAtMostTwentyTurns()
    {
        const int Retained = 20;
        using var repository = await TestRepository.CreateAsync();
        var task = Guid.NewGuid();
        for (var index = 0; index <= Retained; index++)
        {
            _ = await TurnCheckpoints.BeginAsync(repository.Root, task, string.Empty, CancellationToken.None);
        }

        await Assert.That((await TurnCheckpoints.ListAsync(repository.Root, task, CancellationToken.None)).Length).IsEqualTo(Retained);
    }

    /// <summary>A retained turn is recoverable after a real node restart and a severed remote connection.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RecoversAfterNodeRestartAndDisconnection()
    {
        using var repository = await TestRepository.CreateAsync();
        var original = await File.ReadAllTextAsync(Path.Combine(repository.Root, TestRepository.FileName));
        await using var node = new TestNode();
        var task = Guid.NewGuid();
        var backupFolder = string.Empty;
        var id = await TurnCheckpoints.BeginAsync(repository.Root, task, "retained position", CancellationToken.None, node.Settings.Id, rememberFolder: folder =>
        {
            backupFolder = folder;
            CheckpointDeletion.Remember(node.Store.Folder, task, folder);
        });
        repository.Write(TestRepository.FileName, "agent output");
        await TurnCheckpoints.CompleteAsync(repository.Root, id, CancellationToken.None);
        await using var master = new TestMaster(node.Endpoint with { Port = node.Relay.Port });
        await master.ReadyAsync();
        var list = new ProjectCommand(ProjectAction.ListCheckpoints, repository.Root) { Name = task.ToString() };
        await Assert.That((await HostCalls.RunProjectAsync(master.Link, list, CancellationToken.None)).Checkpoints).HasSingleItem();
        node.Relay.Cut();
        await Wait.UntilAsync(() => master.State.State != LinkState.Online);
        await node.RestartAsync();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(repository.Root, TestRepository.FileName))).IsEqualTo("agent output");
        node.Relay.Restore();
        await Wait.UntilAsync(() => master.State.State == LinkState.Online);
        var restore = new ProjectCommand(ProjectAction.RestoreCheckpoint, repository.Root) { Name = id.ToString(), Paths = [TestRepository.FileName] };
        var answer = await HostCalls.RunProjectAsync(master.Link, restore, CancellationToken.None);
        await Assert.That(answer.Problem).IsEmpty();
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(repository.Root, TestRepository.FileName))).IsEqualTo(original);
        node.Relay.Cut();
        await Wait.UntilAsync(() => master.State.State != LinkState.Online);
        await node.RestartAsync();
        master.Link.ForgetRun(task);
        node.Relay.Restore();
        await Wait.UntilAsync(() => !File.Exists(Path.Combine(backupFolder, $"{id:N}.json")));
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(repository.Root, TestRepository.FileName))).IsEqualTo(original);
    }

    /// <summary>An overflow flag survives restart and prevents a partial recovery context from being reused.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PersistsRecoveryContextOverflow()
    {
        const int Oversize = 65 * 1024;
        var state = new TaskState { Request = new(Guid.NewGuid(), "original request", [], [], string.Empty, "original history") };
        state.RememberCheckpointText("complete earlier turn");
        state.RememberCheckpointText(new('x', Oversize));
        state.RememberCheckpointText("later turn");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(state, EngineJsonContext.Default.TaskState);
        var restored = JsonSerializer.Deserialize(bytes, EngineJsonContext.Default.TaskState)!;
        await Assert.That(restored.CheckpointContextExceeded).IsTrue();
        await Assert.That(restored.CheckpointConversation).IsEqualTo("complete earlier turn");
        await Assert.That(restored.Request.History).IsEqualTo("original history");
        await Assert.That(restored.Request.Prompt).IsEqualTo("original request");
    }

    /// <summary>Explicit deletion purges only the selected task's backups and preserves source files.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ExplicitDeletionPurgesCheckpointCopies()
    {
        using var repository = await TestRepository.CreateAsync();
        using var nodeFolder = new TestFolder();
        using var otherRepository = await TestRepository.CreateAsync();
        var deleted = Guid.NewGuid();
        var retained = Guid.NewGuid();
        var host = Guid.NewGuid();
        var checkpointFolder = string.Empty;
        _ = await TurnCheckpoints.BeginAsync(
            repository.Root,
            deleted,
            "deleted conversation",
            CancellationToken.None,
            host,
            rememberFolder: folder =>
            {
                checkpointFolder = folder;
                CheckpointDeletion.Remember(nodeFolder.Path, deleted, folder);
            });
        _ = await TurnCheckpoints.BeginAsync(
            otherRepository.Root,
            deleted,
            "another retained position",
            CancellationToken.None,
            host,
            rememberFolder: folder => CheckpointDeletion.Remember(nodeFolder.Path, deleted, folder));
        var interrupted = Path.Combine(checkpointFolder, $"{deleted:N}.interrupted.tmp");
        await File.WriteAllTextAsync(interrupted, "interrupted private backup");
        _ = await TurnCheckpoints.BeginAsync(repository.Root, retained, RetainedConversation, CancellationToken.None, host);
        CheckpointDeletion.Forget(nodeFolder.Path, deleted, host);
        await Assert.That(await TurnCheckpoints.ListAsync(repository.Root, deleted, CancellationToken.None, host)).IsEmpty();
        await Assert.That(await TurnCheckpoints.ListAsync(otherRepository.Root, deleted, CancellationToken.None, host)).IsEmpty();
        await Assert.That(File.Exists(interrupted)).IsFalse();
        await Assert.That(await TurnCheckpoints.ListAsync(repository.Root, retained, CancellationToken.None, host)).HasSingleItem();
        await Assert.That(File.Exists(Path.Combine(repository.Root, TestRepository.FileName))).IsTrue();
    }

    /// <summary>Replacing a selected file cannot change an unrelated hard-link alias outside the project.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task PreservesUnrelatedHardLink()
    {
        const UnixFileMode Permissions = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead;
        using var repository = await TestRepository.CreateAsync();
        using var outside = new TestFolder();
        var source = Path.Combine(repository.Root, TestRepository.FileName);
        var original = await File.ReadAllTextAsync(source);
        var id = await TurnCheckpoints.BeginAsync(repository.Root, Guid.NewGuid(), string.Empty, CancellationToken.None);
        repository.Write(TestRepository.FileName, AgentChange);
        await TurnCheckpoints.CompleteAsync(repository.Root, id, CancellationToken.None);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(source, Permissions);
        }

        var alias = Path.Combine(outside.Path, "hard-link.txt");
        var start = new ProcessStartInfo(OperatingSystem.IsWindows() ? "cmd.exe" : "ln")
        {
            WorkingDirectory = repository.Root, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        string[] arguments = OperatingSystem.IsWindows() ? ["/d", "/c", "mklink", "/H", alias, source] : [source, alias];
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        await Assert.That((await ToolProcess.RunAsync(start, CancellationToken.None)).IsSuccess).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(alias)).IsEqualTo(AgentChange);
        _ = await TurnCheckpoints.RestoreAsync(repository.Root, id, [TestRepository.FileName], true, CancellationToken.None);
        await Assert.That(await File.ReadAllTextAsync(source)).IsEqualTo(original);
        await Assert.That(await File.ReadAllTextAsync(alias)).IsEqualTo(AgentChange);
        if (!OperatingSystem.IsWindows())
        {
            await Assert.That(File.GetUnixFileMode(source)).IsEqualTo(Permissions);
        }
    }

    /// <summary>Even a damaged record cannot select Git metadata or a dot path segment.</summary>
    /// <param name="path">The unsafe recorded path.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(".GIT/config")]
    [Arguments("./read me.txt")]
    [Arguments("nested/./file.txt")]
    internal async Task RefusesUnsafeRecordPaths(string path)
    {
        const byte AfterByte = 2;
        using var repository = await TestRepository.CreateAsync();
        var id = await TurnCheckpoints.BeginAsync(repository.Root, Guid.NewGuid(), string.Empty, CancellationToken.None);
        var git = (await repository.GitAsync("rev-parse", "--absolute-git-dir")).Trim();
        var recordPath = Path.Combine(git, "agentgrid-turns", $"{id:N}.json");
        var record = JsonSerializer.Deserialize(await File.ReadAllBytesAsync(recordPath), CheckpointJsonContext.Default.CheckpointRecord)!;
        record = record with { Turn = record.Turn with { IsComplete = true, Paths = [path] }, Before = new() { [path] = [1] }, After = new() { [path] = [AfterByte] } };
        await File.WriteAllBytesAsync(recordPath, JsonSerializer.SerializeToUtf8Bytes(record, CheckpointJsonContext.Default.CheckpointRecord));
        var command = new ProjectCommand(ProjectAction.RestoreCheckpoint, repository.Root) { Name = id.ToString(), Paths = [path] };
        await Assert.That((await repository.Service.RunAsync(command, PermissionLevel.Full, CancellationToken.None)).Problem).Contains("Unsupported checkpoint path");
    }
}
