// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>Provides explicit local draft retention and prompt-link review.</summary>
internal sealed partial class ComposerViewModel
{
    /// <summary>Gets the local draft shelf.</summary>
    public DraftShelfViewModel Drafts => field ??= new(folder, this);

    /// <summary>Gets or sets a link to preview without sending.</summary>
    public string PromptLink { get; set => Set(ref field, value ?? string.Empty); } = string.Empty;

    /// <summary>Gets the text of a successfully reviewed prompt link.</summary>
    public string LinkPreview { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets feedback for the prompt link.</summary>
    public string LinkStatus { get; private set => Set(ref field, value); } = string.Empty;

    /// <summary>Gets or sets whether slash-prefixed content is ordinary task text.</summary>
    public bool AsText { get; set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether the draft starts with a provider slash command.</summary>
    public bool IsSlashCommand => Prompt.TrimStart().StartsWith('/');

    /// <summary>Checks a prompt-only link without fetching anything.</summary>
    internal void PreviewLink()
    {
        LinkPreview = string.Empty;
        try
        {
            LinkPreview = PromptLinkReader.Read(PromptLink, TimeProvider.System.GetUtcNow());
            LinkStatus = "Review this text. Load prompt puts it in the composer without sending.";
        }
        catch (ArgumentException exception)
        {
            LinkStatus = exception.Message;
        }
    }

    /// <summary>Loads a reviewed link into an empty composer.</summary>
    internal void LoadLink()
    {
        if (HasDraft)
        {
            LinkStatus = "Stash or clear the current draft before loading this prompt.";
            return;
        }

        PreviewLink();
        if (LinkPreview.Length == 0)
        {
            return;
        }

        Prompt = LinkPreview;
        AsText = IsSlashCommand;
        LinkStatus = "Prompt loaded. Select Start to send it.";
    }

    /// <summary>Copies a retained attachment into the current draft's temporary files.</summary>
    /// <param name="path">The retained copy.</param>
    /// <param name="content">The validated bounded snapshot.</param>
    internal void AddDraftFile(string path, byte[] content)
    {
        var copy = CreatePath($"draft-{Guid.NewGuid():N}", Path.GetExtension(path));
        AgentGrid.Core.Security.PrivateFile.Write(copy, content);
        Add(copy, isTemporary: true);
    }
}
