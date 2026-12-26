// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;

namespace AgentGrid.Tests;

/// <summary>Tests the messages that are written for commits.</summary>
internal sealed class CommitDraftTests
{
    /// <summary>Only the message stays, without its wrapping and without a signature of the agent.</summary>
    /// <param name="answer">What the agent said.</param>
    /// <param name="expected">The message.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("  Add a clock\n", "Add a clock")]
    [Arguments("Here it is:\n```text\nAdd a clock\n\n- It ticks\n```\nBye", "Add a clock\n\n- It ticks")]
    [Arguments("Add a clock\r\n\r\nCo-Authored-By: Agent <a@b.c>", "Add a clock")]
    [Arguments("Add a clock\n\nGenerated with an agent", "Add a clock")]
    [Arguments("", "")]
    internal async Task AnswerIsCleaned(string answer, string expected) => await Assert.That(CommitDraft.Read(answer)).IsEqualTo(expected);

    /// <summary>Without an agent, the message names the files.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task FilesMakeAMessage()
    {
        var added = new ChangeViewModel(new("src/app/New.cs", ChangeKind.Added), isChosen: true);
        var changed = new ChangeViewModel(new("src/core/Old.cs", ChangeKind.Modified), isChosen: true);
        await Assert.That(CommitDraft.Write([added])).IsEqualTo("Add New.cs");
        await Assert.That(CommitDraft.Write([added, changed])).IsEqualTo("Update 2 files in src\n\n- Add src/app/New.cs\n- Update src/core/Old.cs");
    }

    /// <summary>A large change is cut, and its files are still named.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LargeChangesAreCut()
    {
        const int Large = 100_000;
        var prompt = CommitDraft.Ask([new(new("a.txt", ChangeKind.Deleted), isChosen: true)], new('x', Large));
        await Assert.That(prompt.Length).IsLessThan(Large);
        await Assert.That(prompt).Contains("- deleted: a.txt").And.EndsWith("(The rest was cut.)");
    }
}
