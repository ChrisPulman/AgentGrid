// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks the work with project folders against real repositories.</summary>
internal sealed class ProjectTests
{
    /// <summary>A file that no commit contains.</summary>
    private const string NewFile = "new [1].txt";

    /// <summary>Another file that no commit contains.</summary>
    private const string OtherFile = "other.txt";

    /// <summary>The new content of a file.</summary>
    private const string Changed = "changed\n";

    /// <summary>The text of a line that only this side has.</summary>
    private const string Ours = "ours";

    /// <summary>The first branch.</summary>
    private const string Main = "main";

    /// <summary>The state shows the branch, the distance to the remote and every changed file.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task StateListsChanges()
    {
        using var repository = await TestRepository.CreateAsync();
        repository.Write(NewFile, "new\n");
        var committed = await repository.CommitAsync("Second", NewFile);
        await Assert.That(committed.Problem).IsEmpty();
        await Assert.That(committed.State!.Ahead).IsEqualTo(1);
        await Assert.That(committed.State.Files).IsEmpty();
        File.Delete(Path.Combine(repository.Root, NewFile));
        repository.Write(TestRepository.FileName, Changed);
        repository.Write(OtherFile, "other\n");
        var state = (await repository.RunAsync(ProjectAction.Read)).State!;
        await Assert.That(state.Branch).IsEqualTo(Main);
        await Assert.That(state.HasUpstream).IsTrue();
        await Assert.That(Array.ConvertAll(state.Files, static file => (file.Path, file.Kind))).IsEquivalentTo(
            [(NewFile, ChangeKind.Deleted), (TestRepository.FileName, ChangeKind.Modified), (OtherFile, ChangeKind.Added)]);
        var text = (await repository.RunAsync(ProjectAction.ShowChanges, string.Empty, OtherFile, TestRepository.FileName)).Text;
        await Assert.That(text).Contains("+other").And.Contains("+changed").And.DoesNotContain(NewFile);
    }

    /// <summary>Several masters can compare files of the same folder at the same time, and nothing stays in the repository.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task FilesAreComparedTogether()
    {
        using var repository = await TestRepository.CreateAsync();
        repository.Write(TestRepository.FileName, "staged version\n");
        _ = await repository.GitAsync("add", TestRepository.FileName);
        var staged = await repository.GitAsync("diff", "--cached");
        var objects = await repository.GitAsync("count-objects", "-v");
        repository.Write(TestRepository.FileName, Changed);
        repository.Write(NewFile, "untracked version\n");
        var answers = await Task.WhenAll(Array.ConvertAll(new int[6], _ => repository.RunAsync(ProjectAction.ShowChanges, string.Empty, TestRepository.FileName, NewFile)));
        foreach (var answer in answers)
        {
            await Assert.That(answer.Problem).IsEmpty();
            await Assert.That(answer.Text).Contains("+changed").And.Contains("+untracked version");
        }

        await Assert.That(await repository.GitAsync("diff", "--cached")).IsEqualTo(staged);
        await Assert.That(await repository.GitAsync("count-objects", "-v")).IsEqualTo(objects);

        await Assert.That(await repository.GitAsync("for-each-ref", "refs/agentgrid")).IsEmpty();
    }

    /// <summary>A commit takes the chosen files only, even when others are prepared.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task CommitTakesChosenFiles()
    {
        using var repository = await TestRepository.CreateAsync();
        repository.Write(NewFile, "new\n");
        repository.Write(TestRepository.FileName, Changed);
        _ = await repository.GitAsync("add", TestRepository.FileName);
        var answer = await repository.CommitAsync("Only one", NewFile);
        await Assert.That(answer.Problem).IsEmpty();
        await Assert.That(answer.State!.Files).HasSingleItem();
        await Assert.That(answer.State.Files[0].Path).IsEqualTo(TestRepository.FileName);
        await Assert.That((await repository.CommitAsync(" ", TestRepository.FileName)).Problem).Contains("message");
    }

    /// <summary>A clone follows its remote and gets the commits of others.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task CloneFollowsTheRemote()
    {
        using var repository = await TestRepository.CreateAsync();
        var parent = Path.Combine(Path.GetDirectoryName(repository.Root)!, "clones");
        var clone = await repository.Service.RunAsync(new(ProjectAction.Clone, parent) { Name = repository.Remote }, PermissionLevel.AutoEdit, CancellationToken.None);
        await Assert.That(clone.Problem).IsEmpty();
        await Assert.That(clone.Folder).IsEqualTo(Path.Combine(parent, "remote"));
        repository.Write(NewFile, "new\n");
        _ = await repository.CommitAsync("Second", NewFile);
        _ = await repository.RunAsync(ProjectAction.Push);
        var pulled = await repository.Service.RunAsync(new(ProjectAction.Pull, clone.Folder), PermissionLevel.AutoEdit, CancellationToken.None);
        await Assert.That(pulled.Problem).IsEmpty();
        await Assert.That(File.Exists(Path.Combine(clone.Folder, NewFile))).IsTrue();
    }

    /// <summary>A conflict is shown, cannot be skipped and can be solved with either side.</summary>
    /// <param name="action">How to solve it.</param>
    /// <param name="expected">The line that stays.</param>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    [Arguments(ProjectAction.TakeOurs, Ours)]
    [Arguments(ProjectAction.TakeTheirs, "theirs")]
    internal async Task ConflictIsSolved(ProjectAction action, string expected)
    {
        using var repository = await TestRepository.CreateAsync();
        var merge = await repository.CreateConflictAsync();
        await Assert.That(merge.Problem).IsEmpty();
        await Assert.That(merge.State!.Merging).IsEqualTo("other");
        await Assert.That(merge.State.Files[0].Kind).IsEqualTo(ChangeKind.Conflict);
        await Assert.That((await repository.RunAsync(ProjectAction.MarkSolved, string.Empty, TestRepository.FileName)).Problem).Contains("still contains a conflict");
        repository.Write(OtherFile, Changed);
        await Assert.That((await repository.RunAsync(action, string.Empty, OtherFile)).Problem).Contains("has no conflict");
        await Assert.That(repository.Read(OtherFile)).IsEqualTo(Changed);
        File.Delete(Path.Combine(repository.Root, OtherFile));
        var solved = await repository.RunAsync(action, string.Empty, TestRepository.FileName);
        await Assert.That(solved.Problem).IsEmpty();
        await Assert.That(repository.Read(TestRepository.FileName)).IsEqualTo($"one\n{expected}\nthree\n");
        var finished = await repository.RunAsync(ProjectAction.FinishMerge);
        await Assert.That(finished.Problem).IsEmpty();
        await Assert.That(finished.State!.Merging).IsEmpty();
        await Assert.That(finished.State.Files).IsEmpty();
    }

    /// <summary>A merge can be given up.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task MergeIsAborted()
    {
        using var repository = await TestRepository.CreateAsync();
        _ = await repository.CreateConflictAsync();
        var answer = await repository.RunAsync(ProjectAction.AbortMerge);
        await Assert.That(answer.State!.Merging).IsEmpty();
        await Assert.That(repository.Read(TestRepository.FileName)).Contains(Ours);
    }

    /// <summary>Discarded changes can be brought back.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task DiscardKeepsACopy()
    {
        using var repository = await TestRepository.CreateAsync();
        repository.Write(NewFile, "precious\n");
        repository.Write(TestRepository.FileName, Changed);
        var answer = await repository.RunAsync(ProjectAction.Discard, string.Empty, NewFile, TestRepository.FileName);
        await Assert.That(answer.Problem).IsEmpty();
        await Assert.That(answer.State!.Files).IsEmpty();
        await Assert.That(repository.Read(TestRepository.FileName)).StartsWith("one");
        var name = answer.Text[answer.Text.IndexOf("refs/", StringComparison.Ordinal)..].TrimEnd('.');
        await Assert.That(await repository.GitAsync("show", $"{name}:{NewFile}")).IsEqualTo("precious");
    }

    /// <summary>A branch name cannot smuggle in an option, and a host that allows reading only stays unchanged.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task UnsafeCommandsAreRefused()
    {
        using var repository = await TestRepository.CreateAsync();
        await Assert.That((await repository.RunAsync(ProjectAction.Merge, "--abort")).Problem).IsNotEmpty();
        await Assert.That((await repository.RunAsync(ProjectAction.CreateBranch, "--orphan")).Problem).IsNotEmpty();
        var command = new ProjectCommand(ProjectAction.CreateBranch, repository.Root) { Name = "next" };
        var answer = await repository.Service.RunAsync(command, PermissionLevel.ReadOnly, CancellationToken.None);
        await Assert.That(answer.Problem).Contains("read only");
        await Assert.That((await repository.RunAsync(ProjectAction.Read)).State!.Branches).IsEquivalentTo([Main]);
    }

    /// <summary>Folders can be browsed without knowing their names.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task FoldersAreListed()
    {
        using var repository = await TestRepository.CreateAsync();
        var answer = await repository.Service.RunAsync(new(ProjectAction.Browse, Path.GetDirectoryName(repository.Root)!), PermissionLevel.ReadOnly, CancellationToken.None);
        await Assert.That(answer.Entries).Contains(new FolderEntry("project", repository.Root, IsRepository: true));
        await Assert.That(answer.Entries[0].Name).IsEqualTo("..");
    }

    /// <summary>Both kinds of GitHub checks count, and a failed one decides.</summary>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    internal async Task PullRequestsAreRead()
    {
        const int Number = 7;
        var requests = PullRequests.Parse("""
            [{"number":7,"title":"Fix","headRefName":"fix","baseRefName":"main","url":"https://example.com/7","isDraft":true,"mergeable":"CONFLICTING",
              "statusCheckRollup":[{"conclusion":"SUCCESS","status":"COMPLETED"},{"state":"FAILURE"}]},
             {"number":8,"title":"Next","statusCheckRollup":[{"conclusion":"","status":"IN_PROGRESS"},{"conclusion":"SUCCESS"}]},
             {"number":9,"title":"Plain","mergeable":"MERGEABLE","statusCheckRollup":[]}]
            """u8);
        await Assert.That(Array.ConvertAll(requests, static request => request.Checks)).IsEquivalentTo([CheckState.Failed, CheckState.Pending, CheckState.None]);
        await Assert.That(requests[0]).IsEqualTo(new(Number, "Fix", "fix", Main, "https://example.com/7", CheckState.Failed, HasConflicts: true, IsDraft: true));
    }

    /// <summary>A password in the address of a remote is never shown.</summary>
    /// <param name="address">The address.</param>
    /// <param name="expected">What to show.</param>
    /// <returns>A task that ends with the test.</returns>
    [Test]
    [Arguments("https://user:token@example.com/a/b.git", "https://example.com/a/b.git")]
    [Arguments("git@example.com:a/b.git", "git@example.com:a/b.git")]
    internal async Task PasswordIsHidden(string address, string expected) => await Assert.That(Repository.HideAccount(address)).IsEqualTo(expected);
}
