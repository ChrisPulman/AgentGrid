// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace AgentGrid.App.Views;

/// <summary>Shows one paragraph with bold words, code and links. All of it can be selected.</summary>
internal sealed class RichText : SelectableTextBlock
{
    /// <summary>The font of code.</summary>
    private static readonly FontFamily _codeFont = new("Cascadia Mono,Consolas,Menlo,DejaVu Sans Mono,monospace");

    /// <summary>The cursor above a link.</summary>
    private static readonly Cursor _hand = new(StandardCursorType.Hand);

    /// <summary>The links with their places in the text.</summary>
    private readonly List<(int Start, int End, string Address)> _links = [];

    /// <summary>The link that the button was pressed on, or an empty string.</summary>
    private string _pressed = string.Empty;

    /// <summary>Initializes a new instance of the <see cref="RichText"/> class.</summary>
    /// <param name="text">The paragraph.</param>
    /// <param name="isFormatted">Whether the text has marks.</param>
    public RichText(string text, bool isFormatted)
    {
        if (!isFormatted)
        {
            Text = text;
            return;
        }

        var spans = MarkdownInlines.Read(text);
        if (spans is [{ Style: MarkdownStyle.None, Link: "" } single])
        {
            Text = single.Text;
            return;
        }

        var inlines = new InlineCollection();
        var place = 0;
        foreach (var span in spans)
        {
            inlines.Add(Create(span));
            if (span.Link.Length > 0)
            {
                _links.Add((place, place + span.Text.Length, span.Link));
            }

            place += span.Text.Length;
        }

        Inlines = inlines;
    }

    /// <summary>Initializes a new instance of the <see cref="RichText"/> class for an already parsed link.</summary>
    /// <param name="span">The validated link and its original inline styling.</param>
    internal RichText(MarkdownSpan span)
    {
        Inlines = new() { Create(span) };
        _links.Add((0, span.Text.Length, span.Link));
    }

    /// <inheritdoc/>
    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

    /// <inheritdoc/>
    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        _pressed = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ? FindLink(e.GetPosition(this)) : string.Empty;
        base.OnPointerPressed(e);
    }

    /// <inheritdoc/>
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_links.Count == 0)
        {
            return;
        }

        var link = FindLink(e.GetPosition(this));
        Cursor = link.Length > 0 ? _hand : null;
        ToolTip.SetTip(this, link.Length > 0 ? link : null);
    }

    /// <inheritdoc/>
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (this.FindAncestorOfType<DocumentPreview>() is not null)
        {
            _pressed = string.Empty;
            return;
        }

        var link = _pressed;
        _pressed = string.Empty;

        // Someone who selects the text of a link does not want to open it.
        if (link.Length == 0 || SelectionStart != SelectionEnd || link != FindLink(e.GetPosition(this)) || !Uri.TryCreate(link, UriKind.Absolute, out var address))
        {
            return;
        }

        var top = TopLevel.GetTopLevel(this);
        if (top is not MainWindow owner || !owner.TryWorkspaceLink(address))
        {
            _ = top?.Launcher.LaunchUriAsync(address);
        }
    }

    /// <summary>Creates a piece of the paragraph.</summary>
    /// <param name="span">The piece.</param>
    /// <returns>What is shown.</returns>
    private static Run Create(MarkdownSpan span)
    {
        var run = new Run(span.Text);
        if ((span.Style & MarkdownStyle.Bold) != 0)
        {
            run.FontWeight = FontWeight.SemiBold;
        }

        if ((span.Style & MarkdownStyle.Italic) != 0)
        {
            run.FontStyle = FontStyle.Italic;
        }

        if ((span.Style & MarkdownStyle.Strike) != 0)
        {
            run.TextDecorations = Avalonia.Media.TextDecorations.Strikethrough;
        }

        if ((span.Style & MarkdownStyle.Code) != 0)
        {
            run.FontFamily = _codeFont;
            run[!TextElement.BackgroundProperty] = new DynamicResourceExtension("RaisedBrush");
        }

        if (span.Link.Length > 0)
        {
            run.TextDecorations = Avalonia.Media.TextDecorations.Underline;
            run[!TextElement.ForegroundProperty] = new DynamicResourceExtension("AccentBrush");
        }

        return run;
    }

    /// <summary>Finds the link at a place.</summary>
    /// <param name="point">The place.</param>
    /// <returns>Its address, or an empty string.</returns>
    private string FindLink(Point point)
    {
        if (_links.Count == 0)
        {
            return string.Empty;
        }

        var hit = TextLayout.HitTestPoint(new(point.X - Padding.Left, point.Y - Padding.Top));
        if (!hit.IsInside)
        {
            return string.Empty;
        }

        var place = hit.CharacterHit.FirstCharacterIndex;
        return _links.Find(link => place >= link.Start && place < link.End).Address ?? string.Empty;
    }
}
