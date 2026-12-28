// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.Engine.Projects;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Checks local retention and explicit review before sending reused material.</summary>
internal sealed class DraftWorkflowTests
{
    /// <summary>A paste large enough to become a file.</summary>
    private const int LongPaste = 9_000;

    /// <summary>The link validity in minutes.</summary>
    private const int LinkMinutes = 5;

    /// <summary>The typed answer.</summary>
    private const string AnswerText = "Use these details";

    /// <summary>The synthetic file content.</summary>
    private const string PanelFact = "cobalt ceramic";

    /// <summary>The private shelf directory.</summary>
    private const string ShelfFolderName = "drafts";

    /// <summary>The retained fixture name.</summary>
    private const string RetainedFileName = "retained.txt";

    /// <summary>The private copied fixture name pattern.</summary>
    private const string RetainedFilePattern = "*-0-retained.txt";

    /// <summary>The text reference fixture name.</summary>
    private const string FactFileName = "fact.txt";

    /// <summary>A stashed clipboard attachment survives clearing and deleting its shelf copy.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task StashedFilesAreIndependentAndRestoringNeverSends()
    {
        using var folder = new TestFolder();
        using var composer = new ComposerViewModel(folder.Path);
        composer.Prompt = "Review the observatory.";
        await Assert.That(composer.TryAddText(new('x', LongPaste))).IsTrue();
        composer.Drafts.Stash();
        await Assert.That(composer.HasDraft).IsFalse();
        using var reloaded = new ComposerViewModel(folder.Path);
        reloaded.Drafts.Selected = reloaded.Drafts.Items[0];
        reloaded.Drafts.Restore();
        await Assert.That(reloaded.Prompt).IsEqualTo("Review the observatory.");
        await Assert.That(reloaded.Attachments.Count).IsEqualTo(1);
        var path = reloaded.Attachments[0].FilePath;
        reloaded.Drafts.Delete();
        await Assert.That(File.Exists(path)).IsTrue();
        reloaded.Clear();
        await Assert.That(File.Exists(path)).IsFalse();
    }

    /// <summary>Loading a prompt link preserves an existing draft until the user stashes it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LinkPreviewRequiresExplicitLoadAndPreservesDraft()
    {
        using var folder = new TestFolder();
        using var composer = new ComposerViewModel(folder.Path);
        composer.PromptLink = $"agentgrid://prompt?text=Check%20panels&expires={TimeProvider.System.GetUtcNow().AddMinutes(LinkMinutes).ToUnixTimeSeconds()}";
        composer.PreviewLink();
        await Assert.That(composer.LinkPreview).IsEqualTo("Check panels");
        await Assert.That(composer.Prompt).IsEmpty();
        composer.Prompt = "Existing draft";
        composer.LoadLink();
        await Assert.That(composer.Prompt).IsEqualTo("Existing draft");
        composer.Drafts.Stash();
        composer.LoadLink();
        await Assert.That(composer.Prompt).IsEqualTo("Check panels");
    }

    /// <summary>Invalid links never select files, tools, providers or send actions.</summary>
    /// <param name="link">The unsupported URI.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("https://example.com/?text=test")]
    [Arguments("agentgrid://prompt?text=test&expires=1")]
    [Arguments("agentgrid://prompt?text=test&text=other&expires=9999999999")]
    [Arguments("agentgrid://prompt?text=test&expires=9999999999&file=/etc/passwd")]
    internal async Task RejectsUnsafeOrExpiredLinks(string link) =>
        await Assert.That(() => PromptLinkReader.Read(link, TimeProvider.System.GetUtcNow())).Throws<ArgumentException>();

    /// <summary>A shared link cannot opt a draft into a native command.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LinkedCommandDefaultsToText()
    {
        using var folder = new TestFolder();
        using var composer = new ComposerViewModel(folder.Path);
        composer.PromptLink = $"agentgrid://prompt?text=%2Fcompact&expires={TimeProvider.System.GetUtcNow().AddMinutes(LinkMinutes).ToUnixTimeSeconds()}";
        composer.LoadLink();
        await Assert.That(composer.Prompt).IsEqualTo("/compact");
        await Assert.That(composer.AsText).IsTrue();
        composer.Clear();
        await Assert.That(composer.AsText).IsFalse();
    }

    /// <summary>Slash text stays unchanged for providers that support it.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SlashDraftRemainsExplicit()
    {
        using var folder = new TestFolder();
        using var composer = new ComposerViewModel(folder.Path) { Prompt = "/review current changes" };
        await Assert.That(composer.IsSlashCommand).IsTrue();
        await Assert.That(composer.GetPrompt()).IsEqualTo("/review current changes");
        composer.Drafts.Stash();
        await Assert.That(composer.Prompt).IsEmpty();
    }

    /// <summary>Changes to the owner's rules are respected after an attachment preview.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReplyFileRechecksLocalPolicy()
    {
        using var folder = new TestFolder();
        var lane = new LaneViewModel(new(Guid.NewGuid(), 0), new("Reviewer", "Claude", "Studio", string.Empty, string.Empty));
        var approval = new ApprovalViewModel(lane, 1, new(new("Review", string.Empty), [new("File", "Which report?", false, [])])) { ProjectId = Guid.NewGuid() };
        var question = approval.Questions[0];
        question.ReplyPolicies = new(folder.Path);
        question.Own = AnswerText;
        var path = Path.Combine(folder.Path, "denied.txt");
        await File.WriteAllTextAsync(path, PanelFact);
        question.AttachTextFile(path);
        await Assert.That(question.ValidateFiles()).IsTrue();
        question.ReplyPolicies.Set(new() { ProjectId = approval.ProjectId, Folder = folder.Path, Rules = [new("path", path, ProjectPolicyRule.Deny)] });
        await Assert.That(question.ValidateFiles()).IsFalse();
        await Assert.That(question.Own).IsEqualTo(AnswerText);
        question.RemoveReplyFile();
        question.AttachTextFile(path);
        await Assert.That(question.FilePreview).IsEmpty();
        await Assert.That(question.FileStatus).Contains("denies");
    }

    /// <summary>Supported text replies are immutable previews and unsupported files preserve them.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReplyFilesAreBoundedAndRequireSend()
    {
        const int AfterReplyExpiryHours = 2;
        using var folder = new TestFolder();
        var lane = new LaneViewModel(new(Guid.NewGuid(), 0), new("Worker", "Codex", "Host", string.Empty, string.Empty));
        var approval = new ApprovalViewModel(lane, 1, new(new("Question", string.Empty), [new("Panels", "Which panels?", false, [])]));
        var question = approval.Questions[0];
        var clock = new ManualTime();
        question.FileClock = clock;
        question.Own = AnswerText;
        var path = Path.Combine(folder.Path, "panels.txt");
        await File.WriteAllTextAsync(path, PanelFact);
        question.AttachTextFile(path);
        await File.WriteAllTextAsync(path, "changed after preview");
        await Assert.That(question.GetText()).Contains(PanelFact);
        await Assert.That(question.GetText()).DoesNotContain("changed after preview");
        await Assert.That(question.IsAnswered).IsFalse();
        var unsupported = Path.Combine(folder.Path, "image.png");
        await File.WriteAllTextAsync(unsupported, "binary");
        question.AttachTextFile(unsupported);
        await Assert.That(question.Own).IsEqualTo(AnswerText);
        await Assert.That(question.GetText()).Contains(PanelFact);
        clock.Advance(TimeSpan.FromHours(AfterReplyExpiryHours));
        await Assert.That(question.CanAnswer).IsFalse();
        await Assert.That(question.GetText()).IsEqualTo(AnswerText);
        question.RemoveReplyFile();
        await Assert.That(question.GetText()).IsEqualTo(AnswerText);
    }

    /// <summary>Expired shelf entries and their copies are removed when the shelf is opened.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ExpiredShelfPurgesOnlyItsFiles()
    {
        const int AfterExpiryDays = 8;
        using var folder = new TestFolder();
        using var composer = new ComposerViewModel(folder.Path) { Prompt = "Retained draft" };
        var clock = new ManualTime();
        var shelf = new DraftShelfViewModel(folder.Path, composer, clock);
        shelf.Stash();
        await Assert.That(shelf.Items.Length).IsEqualTo(1);
        clock.Advance(TimeSpan.FromDays(AfterExpiryDays));
        var expired = new DraftShelfViewModel(folder.Path, composer, clock);
        await Assert.That(expired.Items).IsEmpty();
        await Assert.That(composer.Prompt).IsEmpty();
    }

    /// <summary>A failed file snapshot leaves the original draft and files available.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task OversizedDraftPreservesCurrentWork()
    {
        const long OverLimitBytes = (16 * 1024 * 1024) + 1;
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, "large.txt");
        await using (var file = File.Create(path))
        {
            file.SetLength(OverLimitBytes);
        }

        using var composer = new ComposerViewModel(folder.Path) { Prompt = "Keep this draft" };
        composer.AddFile(path);
        composer.Drafts.Stash();
        await Assert.That(composer.Prompt).IsEqualTo("Keep this draft");
        await Assert.That(composer.Attachments.Count).IsEqualTo(1);
        await Assert.That(composer.Drafts.Items).IsEmpty();
        await Assert.That(composer.Drafts.Status).Contains("preserved");
    }

    /// <summary>A damaged shelf cannot be overwritten by a new stash.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DamagedShelfPreservesMetadataAndCurrentDraft()
    {
        using var folder = new TestFolder();
        var directory = Path.Combine(folder.Path, ShelfFolderName);
        _ = Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "drafts.json");
        const string damaged = "{incomplete";
        await File.WriteAllTextAsync(path, damaged);
        using var composer = new ComposerViewModel(folder.Path) { Prompt = "Do not lose this" };
        composer.Drafts.Stash();
        await Assert.That(composer.Prompt).IsEqualTo("Do not lose this");
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(damaged);
        await Assert.That(composer.Drafts.Items).IsEmpty();
        await Assert.That(composer.Drafts.Status).Contains("preserved");
    }

    /// <summary>All question attachments are checked again before the combined reply is sent.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task EarlierReplyExpiryKeepsTheDeckOpen()
    {
        const int AfterExpiryHours = 2;
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, FactFileName);
        await File.WriteAllTextAsync(path, PanelFact);
        var clock = new ManualTime();
        var lane = new LaneViewModel(new(Guid.NewGuid(), 0), new("Worker", "Codex", "Host", string.Empty, string.Empty));
        var approval = new ApprovalViewModel(lane, 1, new(new("Question", string.Empty), [new("First", "First?", false, []), new("Next", "Next?", false, [])]));
        var sent = false;
        var deck = new QuestionDeckViewModel(_ => sent = true);
        deck.Add(approval);
        var first = approval.Questions[0];
        first.FileClock = clock;
        first.Own = AnswerText;
        first.AttachTextFile(path);
        deck.Accept();
        clock.Advance(TimeSpan.FromHours(AfterExpiryHours));
        deck.Current!.Own = "Second reply";
        deck.Accept();
        await Assert.That(sent).IsFalse();
        await Assert.That(deck.Current).IsEqualTo(first);
        await Assert.That(first.Own).IsEqualTo(AnswerText);
        first.RemoveReplyFile();
        deck.Accept();
        await Assert.That(sent).IsTrue();
    }

    /// <summary>Malformed entry shapes remain private and cannot overwrite current work.</summary>
    /// <param name="shape">The invalid retained shape.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("null-entry")]
    [Arguments("null-prompt")]
    [Arguments("null-files")]
    [Arguments("duplicate-id")]
    [Arguments("excess-entries")]
    internal async Task InvalidMetadataShapePreservesShelf(string shape)
    {
        const int OverMaximumDrafts = 13;
        using var folder = new TestFolder();
        var entry = $$"""{"Id":"{{Guid.NewGuid()}}","Created":"{{TimeProvider.System.GetUtcNow():O}}","Prompt":"Kept","Files":[]}""";
        var entries = new string[OverMaximumDrafts];
        Array.Fill(entries, entry);
        var json = shape switch
        {
            "null-entry" => "[null]",
            "null-prompt" => $"[{entry.Replace("\"Kept\"", "null", StringComparison.Ordinal)}]",
            "null-files" => $"[{entry.Replace("\"Files\":[]", "\"Files\":null", StringComparison.Ordinal)}]",
            "duplicate-id" => $"[{entry},{entry}]",
            _ => $"[{string.Join(',', entries)}]",
        };
        var shelfFolder = Path.Combine(folder.Path, ShelfFolderName);
        _ = Directory.CreateDirectory(shelfFolder);
        var path = Path.Combine(shelfFolder, "drafts.json");
        await File.WriteAllTextAsync(path, json);
        using var composer = new ComposerViewModel(folder.Path) { Prompt = AnswerText };
        composer.Drafts.Stash();
        await Assert.That(composer.Drafts.Items).IsEmpty();
        await Assert.That(composer.Prompt).IsEqualTo(AnswerText);
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(json);
    }

    /// <summary>Retention is refreshed on the same shelf instance before another user operation.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ExistingShelfRefreshesExpiredCopies()
    {
        const int AfterExpiryDays = 8;
        using var folder = new TestFolder();
        using var composer = new ComposerViewModel(folder.Path) { Prompt = AnswerText };
        var path = Path.Combine(folder.Path, RetainedFileName);
        await File.WriteAllTextAsync(path, PanelFact);
        composer.AddFile(path);
        var clock = new ManualTime();
        var shelf = new DraftShelfViewModel(folder.Path, composer, clock);
        shelf.Stash();
        var retained = Directory.GetFiles(Path.Combine(folder.Path, ShelfFolderName), RetainedFilePattern);
        await Assert.That(retained.Length).IsEqualTo(1);
        clock.Advance(TimeSpan.FromDays(AfterExpiryDays));
        shelf.Refresh();
        await Assert.That(shelf.Items).IsEmpty();
        await Assert.That(File.Exists(retained[0])).IsFalse();
        await Assert.That(File.Exists(path)).IsTrue();
    }

    /// <summary>A retained file that grows after stashing cannot bypass the restore limit.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task GrownRetainedFilePreservesCurrentComposer()
    {
        const long OverLimitBytes = (16 * 1024 * 1024) + 1;
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, RetainedFileName);
        await File.WriteAllTextAsync(path, PanelFact);
        using var composer = new ComposerViewModel(folder.Path) { Prompt = PanelFact };
        composer.AddFile(path);
        composer.Drafts.Stash();
        var retained = Directory.GetFiles(Path.Combine(folder.Path, ShelfFolderName), RetainedFilePattern)[0];
        await using (var file = File.OpenWrite(retained))
        {
            file.SetLength(OverLimitBytes);
        }

        composer.Prompt = AnswerText;
        composer.Drafts.Selected = composer.Drafts.Items[0];
        composer.Drafts.Restore();
        await Assert.That(composer.Prompt).IsEqualTo(AnswerText);
        await Assert.That(composer.Attachments).IsEmpty();
        await Assert.That(composer.Drafts.Status).Contains("limit");
    }

    /// <summary>Text replies reject a selected file below a linked directory.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task TextReferenceRejectsLinkedAncestor()
    {
        using var folder = new TestFolder();
        var target = Path.Combine(folder.Path, "target");
        var link = Path.Combine(folder.Path, "linked");
        _ = Directory.CreateDirectory(target);
        await File.WriteAllTextAsync(Path.Combine(target, FactFileName), PanelFact);
        try
        {
            _ = Directory.CreateSymbolicLink(link, target);
        }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows())
        {
            Skip.When(true, "Creating symbolic links requires Windows developer mode or administrator rights.");
        }

        await Assert.That(() => TextReference.Read(Path.Combine(link, FactFileName))).Throws<IOException>();
    }

    /// <summary>Replacing a retained file with a link cannot introduce linked content during restore.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task LinkedRetainedFilePreservesCurrentComposer()
    {
        using var folder = new TestFolder();
        var path = Path.Combine(folder.Path, RetainedFileName);
        await File.WriteAllTextAsync(path, PanelFact);
        using var composer = new ComposerViewModel(folder.Path) { Prompt = PanelFact };
        composer.AddFile(path);
        composer.Drafts.Stash();
        var retained = Directory.GetFiles(Path.Combine(folder.Path, ShelfFolderName), RetainedFilePattern)[0];
        File.Delete(retained);
        try
        {
            _ = File.CreateSymbolicLink(retained, path);
        }
        catch (UnauthorizedAccessException) when (OperatingSystem.IsWindows())
        {
            Skip.When(true, "Creating symbolic links requires Windows developer mode or administrator rights.");
        }

        composer.Prompt = AnswerText;
        composer.Drafts.Selected = composer.Drafts.Items[0];
        composer.Drafts.Restore();
        await Assert.That(composer.Prompt).IsEqualTo(AnswerText);
        await Assert.That(composer.Attachments).IsEmpty();
        await Assert.That(composer.Drafts.Status).Contains("Linked");
    }
}
