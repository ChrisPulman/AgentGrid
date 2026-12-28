// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Verifies that a local hook cannot silently include other content in a reviewed commit.</summary>
internal sealed class ReviewHookTests
{
    /// <summary>A hook expands the private index and the original branch must not advance.</summary>
    /// <returns>The real Git checks.</returns>
    [Test]
    internal async Task ChangedTreeIsNotPublished()
    {
        using var repo = await TestRepository.CreateAsync();
        repo.Write(TestRepository.FileName, "chosen\n");
        _ = await repo.GitAsync("add", "--", TestRepository.FileName);
        repo.Write("extra.txt", "other work\n");
        var hook = Path.Combine(repo.Root, ".git", "hooks", "pre-commit");
        await File.WriteAllTextAsync(hook, "#!/bin/sh\ngit add -- extra.txt\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        var preview = await ReviewCommits.PreviewAsync(repo.Root, TestRepository.FileName, CancellationToken.None);
        await Assert.That(() => ReviewCommits.CommitAsync(repo.Root, preview, "Selected only", CancellationToken.None)).Throws<InvalidOperationException>();
        await Assert.That(await repo.GitAsync("rev-parse", "HEAD")).IsEqualTo(preview.Head);
        await Assert.That(await repo.GitAsync("diff", "--cached", "--name-only")).IsEqualTo(TestRepository.FileName);
        await Assert.That(repo.Read("extra.txt")).IsEqualTo("other work\n");
    }
}
