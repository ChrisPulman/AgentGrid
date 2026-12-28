// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Generation;
using AgentGrid.App.ViewModels;
using AgentGrid.Core.Contracts;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Tests provider-independent draft shaping and validation.</summary>
internal sealed class GenerationDraftTests
{
    /// <summary>Local drafts are deterministic and satisfy their purpose's validation rules.</summary>
    /// <param name="purpose">The requested draft.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(GenerationPurpose.Title)]
    [Arguments(GenerationPurpose.Branch)]
    [Arguments(GenerationPurpose.PullRequest)]
    [Arguments(GenerationPurpose.Cleanup)]
    internal async Task LocalSuggestionsAreValid(GenerationPurpose purpose)
    {
        const string input = "Add task draft review\nPreserve the task until confirmed.";
        var suggestion = GenerationDraft.Suggest(purpose, input);
        await Assert.That(GenerationDraft.Suggest(purpose, input)).IsEqualTo(suggestion);
        await Assert.That(GenerationDraft.Validate(purpose, suggestion)).IsEqualTo(string.Empty);
        await Assert.That(GenerationDraft.Instruction(purpose).Contains("untrusted data", StringComparison.Ordinal)).IsTrue();
    }

    /// <summary>Invalid branch syntax cannot become a Git argument.</summary>
    /// <param name="branch">The invalid branch.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("--help")]
    [Arguments("work/../main")]
    [Arguments("work//task")]
    [Arguments("work/task.lock")]
    [Arguments("HEAD")]
    [Arguments("work/task\nmain")]
    [Arguments("work/Task")]
    [Arguments("work/task-")]
    internal async Task InvalidBranchesAreRejected(string branch) =>
        await Assert.That(GenerationDraft.Validate(GenerationPurpose.Branch, branch).Length > 0).IsTrue();

    /// <summary>Sources and results obey hard limits.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task BoundsAreEnforced()
    {
        const int sourceLimit = 12_000;
        const int oversizedLength = 13_000;
        const int oversizedTitleLength = 81;
        const int oversizedBranchLength = 101;
        var oversized = new string('x', oversizedLength);
        var source = GenerationDraft.Source(GenerationPurpose.Title, null, oversized);
        await Assert.That(source.Length).IsEqualTo(sourceLimit);
        await Assert.That(GenerationDraft.Validate(GenerationPurpose.Cleanup, oversized).Length > 0).IsTrue();
        await Assert.That(GenerationDraft.Validate(GenerationPurpose.Title, new('x', oversizedTitleLength)).Length > 0).IsTrue();
        await Assert.That(GenerationDraft.Validate(GenerationPurpose.Branch, new('x', oversizedBranchLength)).Length > 0).IsTrue();
        await Assert.That(GenerationDraft.Source(GenerationPurpose.Cleanup, null, " ")).IsEqualTo(string.Empty);
    }

    /// <summary>PR validation requires a Conventional Commit title and a body.</summary>
    /// <param name="draft">The invalid PR.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("Add draft review\n\nDescription")]
    [Arguments("feat: add review")]
    [Arguments("feat: add review\n\n")]
    [Arguments("feat: add review\n\0Description")]
    internal async Task InvalidPullRequestsAreRejected(string draft) =>
        await Assert.That(GenerationDraft.Validate(GenerationPurpose.PullRequest, draft).Length > 0).IsTrue();

    /// <summary>Cleanup preserves the supplied meaning and code without synthesizing facts.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CleanupOnlyNormalizesOuterWhitespaceAndLineEndings()
    {
        const string input = "  User: maybe fix this\r\n```cs\r\nvar x = 1;\r\n```  ";
        const string expected = "User: maybe fix this\n```cs\nvar x = 1;\n```";
        await Assert.That(GenerationDraft.Suggest(GenerationPurpose.Cleanup, input)).IsEqualTo(expected);
        await Assert.That(GenerationDraft.Suggest(GenerationPurpose.Branch, "!!!")).IsEqualTo("work/update-task");
        await Assert.That(GenerationDraft.Suggest(GenerationPurpose.Title, string.Empty)).IsEqualTo("Update task");
    }

    /// <summary>Cleanup sources expose public messages with speakers while excluding private and operational entries.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CleanupSourcesExcludeReasoningAndTools()
    {
        var summary = new RunSummary(Guid.NewGuid(), true, Guid.NewGuid(), 0, RunPhase.Running, "Task");
        var thread = new ThreadViewModel(summary, Guid.NewGuid(), static (_, _) => { }, new NoQueues());
        thread.Main.Items.Clear();
        thread.Main.Items.Add(new(ItemKind.Prompt, "Question"));
        thread.Main.Items.Add(new(ItemKind.Answer, "Answer"));
        thread.Main.Items.Add(new(ItemKind.Message, "Follow up"));
        thread.Main.Items.Add(new(ItemKind.Reasoning, "Private reasoning"));
        thread.Main.Items.Add(new(ItemKind.Activity, "Tool result"));
        thread.Main.Items.Add(new(ItemKind.Note, "Step status"));
        var source = GenerationDraft.Source(GenerationPurpose.Cleanup, thread, string.Empty);
        await Assert.That(source).IsEqualTo("User: Question\nAssistant: Answer\nUser: Follow up");
        await Assert.That(GenerationDraft.Source(GenerationPurpose.Title, thread, "Composer text")).IsEqualTo("Composer text");
        await Assert.That(GenerationDraft.Source(GenerationPurpose.Title, thread, string.Empty)).IsEqualTo("Task");
    }

    /// <summary>A source boundary never leaves the high half of a surrogate pair at the end.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SourceTruncationPreservesSurrogatePairs()
    {
        const int prefixLength = 11_999;
        var input = $"{new string('x', prefixLength)}\U0001F600";
        var source = GenerationDraft.Source(GenerationPurpose.Cleanup, null, input);
        await Assert.That(source.Length).IsEqualTo(prefixLength);
        await Assert.That(char.IsHighSurrogate(source[^1])).IsFalse();
    }
}
