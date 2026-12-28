// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises individual hunk review against real disposable Git repositories.</summary>
internal sealed class ReviewHunkTests
{
    /// <summary>A second tracked file whose index entry must survive.</summary>
    private const string Other = "other.txt";

    /// <summary>The first independently reviewed edit.</summary>
    private const string FirstChange = "first change";

    /// <summary>The second independently reviewed edit.</summary>
    private const string LastChange = "last change";

    /// <summary>The number of independent change sites.</summary>
    private const int HunkCount = 2;

    /// <summary>Stages and unstages one of two distant edits while retaining unrelated edits.</summary>
    /// <returns>The index and working-file assertions.</returns>
    [Test]
    internal async Task StagesAndUnstagesIndividualHunk()
    {
        using var repo = await PrepareAsync();
        repo.Write(TestRepository.FileName, Text(FirstChange, LastChange));
        repo.Write(Other, "already staged\n");
        _ = await repo.GitAsync("add", "--", Other);
        repo.Write(Other, "unstaged too\n");
        var hunks = await ReviewHunks.ListAsync(repo.Root, TestRepository.FileName, false, CancellationToken.None);
        await Assert.That(hunks.Length).IsEqualTo(HunkCount);
        await ReviewHunks.ApplyAsync(repo.Root, hunks[0], CancellationToken.None);
        var indexed = await repo.GitAsync("show", $":{TestRepository.FileName}");
        await Assert.That(indexed).Contains(FirstChange);
        await Assert.That(indexed).DoesNotContain(LastChange);
        await Assert.That(repo.Read(TestRepository.FileName)).IsEqualTo(Text(FirstChange, LastChange));
        var remaining = await ReviewHunks.ListAsync(repo.Root, TestRepository.FileName, false, CancellationToken.None);
        await Assert.That(remaining.Length).IsEqualTo(1);
        var staged = await ReviewHunks.ListAsync(repo.Root, TestRepository.FileName, true, CancellationToken.None);
        await Assert.That(staged.Length).IsEqualTo(1);
        await ReviewHunks.ApplyAsync(repo.Root, staged[0], CancellationToken.None);
        await Assert.That(await repo.GitAsync("diff", "--cached", "--", TestRepository.FileName)).IsEmpty();
        await Assert.That(await repo.GitAsync("show", $":{Other}")).IsEqualTo("already staged");
        await Assert.That(repo.Read(Other)).IsEqualTo("unstaged too\n");
        await Assert.That(repo.Read(TestRepository.FileName)).IsEqualTo(Text(FirstChange, LastChange));
    }

    /// <summary>Independent staged edits in the same file survive another hunk's stage and unstage.</summary>
    /// <returns>The same-file index preservation assertions.</returns>
    [Test]
    internal async Task PreservesOtherStagedHunkInSameFile()
    {
        using var repo = await PrepareAsync();
        repo.Write(TestRepository.FileName, Text(FirstChange, "last"));
        _ = await repo.GitAsync("add", "--", TestRepository.FileName);
        repo.Write(TestRepository.FileName, Text(FirstChange, LastChange));
        var hunks = await ReviewHunks.ListAsync(repo.Root, TestRepository.FileName, false, CancellationToken.None);
        await Assert.That(hunks.Length).IsEqualTo(1);
        await ReviewHunks.ApplyAsync(repo.Root, hunks[0], CancellationToken.None);
        var staged = await ReviewHunks.ListAsync(repo.Root, TestRepository.FileName, true, CancellationToken.None);
        await Assert.That(staged.Length).IsEqualTo(HunkCount);
        await ReviewHunks.ApplyAsync(repo.Root, staged[1], CancellationToken.None);
        await Assert.That(await repo.GitAsync("show", $":{TestRepository.FileName}")).IsEqualTo(Text(FirstChange, "last").TrimEnd('\n'));
        await Assert.That(repo.Read(TestRepository.FileName)).IsEqualTo(Text(FirstChange, LastChange));
    }

    /// <summary>Changes anywhere in the reviewed file, its index, or HEAD invalidate approval.</summary>
    /// <param name="change">The stale or malicious input to exercise.</param>
    /// <returns>The refusal and untouched-index assertions.</returns>
    [Test]
    [Arguments("outside")]
    [Arguments("index")]
    [Arguments("head")]
    [Arguments("patch")]
    [Arguments("path")]
    internal async Task RejectsStaleOrModifiedHunk(string change)
    {
        using var repo = await PrepareAsync();
        repo.Write(TestRepository.FileName, Text(FirstChange, LastChange));
        var hunks = await ReviewHunks.ListAsync(repo.Root, TestRepository.FileName, false, CancellationToken.None);
        var hunk = hunks[0];
        switch (change)
        {
            case "outside":
            {
                repo.Write(TestRepository.FileName, Text(FirstChange, "different last change"));
                break;
            }

            case "index":
            {
                _ = await repo.GitAsync("add", "--", TestRepository.FileName);
                break;
            }

            case "head":
            {
                _ = await repo.GitAsync("commit", "--allow-empty", "-m", "Advance HEAD");
                break;
            }

            case "patch":
            {
                hunk = hunk with { Patch = hunk.Patch.Replace(FirstChange, "injected change", StringComparison.Ordinal) };
                break;
            }

            case "path":
            {
                hunk = hunk with { Path = ":(glob)*" };
                break;
            }
        }

        var before = await repo.GitAsync("write-tree");
        var refused = false;
        try
        {
            await ReviewHunks.ApplyAsync(repo.Root, hunk, CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            refused = true;
        }

        await Assert.That(refused).IsTrue();
        await Assert.That(await repo.GitAsync("write-tree")).IsEqualTo(before);
    }

    /// <summary>Unsupported new, deleted, and binary files never become partial patches.</summary>
    /// <param name="kind">The unsupported file operation.</param>
    /// <returns>The refusal assertions.</returns>
    [Test]
    [Arguments("new")]
    [Arguments("deleted")]
    [Arguments("binary")]
    internal async Task RejectsUnsupportedChanges(string kind)
    {
        using var repo = await PrepareAsync();
        var path = TestRepository.FileName;
        if (kind == "new")
        {
            path = "new.txt";
            repo.Write(path, "new text\n");
        }
        else if (kind == "deleted")
        {
            File.Delete(Path.Combine(repo.Root, path));
        }
        else
        {
            await File.WriteAllBytesAsync(Path.Combine(repo.Root, path), [0, 1, byte.MaxValue]);
        }

        var refused = false;
        try
        {
            _ = await ReviewHunks.ListAsync(repo.Root, path, false, CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            refused = true;
        }

        await Assert.That(refused).IsTrue();
        await Assert.That(await repo.GitAsync("diff", "--cached")).IsEmpty();
    }

    /// <summary>Creates a baseline long enough for two independent hunks.</summary>
    /// <returns>The initialized repository.</returns>
    private static async Task<TestRepository> PrepareAsync()
    {
        var repo = await TestRepository.CreateAsync();
        repo.Write(TestRepository.FileName, Text("first", "last"));
        repo.Write(Other, "original\n");
        _ = await repo.CommitAsync("Hunk baseline", TestRepository.FileName, Other);
        return repo;
    }

    /// <summary>Creates two separated change sites with stable intervening context.</summary>
    /// <param name="first">The first line.</param>
    /// <param name="last">The last line.</param>
    /// <returns>The complete text including its final line break.</returns>
    private static string Text(string first, string last) =>
        $"{first}\nline 2\nline 3\nline 4\nline 5\nline 6\nline 7\nline 8\nline 9\nline 10\nline 11\nline 12\n{last}\n";
}
