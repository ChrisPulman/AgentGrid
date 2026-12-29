// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.App.ViewModels;

/// <summary>Is one entry of a transcript.</summary>
/// <param name="kind">The kind of entry.</param>
/// <param name="text">The text to start with.</param>
internal class TranscriptItem(ItemKind kind, string text) : ViewModel
{
    /// <summary>Gets or sets the kind of entry.</summary>
    public ItemKind Kind
    {
        get;
        set
        {
            if (!Set(ref field, value))
            {
                return;
            }

            Raise(nameof(IsHeading));
            Raise(nameof(IsFormatted));
            Raise(nameof(IsPrompt));
            Raise(nameof(IsRequest));
        }
    } = kind;

    /// <summary>Gets or sets the text.</summary>
    public string Text { get; set => Set(ref field, value); } = text;

    /// <summary>Gets or sets the completed embedded reply and its readable fallback.</summary>
    public ReplyContent? Reply { get; set => Set(ref field, value); }

    /// <summary>Gets a value indicating whether this is a request.</summary>
    public bool IsPrompt => Kind == ItemKind.Prompt;

    /// <summary>Gets a value indicating whether somebody asks the agent for something here.</summary>
    public bool IsRequest => Kind is ItemKind.Prompt or ItemKind.Message;

    /// <summary>Gets a value indicating whether this is a heading.</summary>
    public bool IsHeading => Kind == ItemKind.Heading;

    /// <summary>Gets a value indicating whether this entry supports Markdown.</summary>
    public bool IsFormatted => IsRequest || Kind is ItemKind.Answer or ItemKind.Heading or ItemKind.Reasoning;

    /// <summary>Gets a value indicating whether this is code.</summary>
    public bool IsCode => Kind == ItemKind.Code;

    /// <summary>Gets a value indicating whether this is less important than the answer.</summary>
    public bool IsQuiet => Kind is ItemKind.Reasoning or ItemKind.Activity or ItemKind.Note;
}
