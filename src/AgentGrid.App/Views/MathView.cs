// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Buffers;
using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace AgentGrid.App.Views;

/// <summary>Shows transcript mathematics with selectable source and native accessible content.</summary>
internal sealed class MathView : StackPanel
{
    /// <summary>The transcript source.</summary>
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<MathView, string?>(nameof(Text));

    /// <summary>Whether Markdown and math are allowed in this transcript item.</summary>
    public static readonly StyledProperty<bool> IsFormattedProperty = AvaloniaProperty.Register<MathView, bool>(nameof(IsFormatted), true);

    /// <summary>The inherited application-wide rendering preference.</summary>
    public static readonly AttachedProperty<bool> RenderMathProperty =
        AvaloniaProperty.RegisterAttached<MathView, Control, bool>("RenderMath", true, inherits: true);

    /// <summary>The display mathematics font size.</summary>
    private const double DisplaySize = 20;

    /// <summary>The inline mathematics font size.</summary>
    private const double InlineSize = 16;

    /// <summary>The display expression vertical margin.</summary>
    private const double DisplayGap = 8;

    /// <summary>The characters that can start mathematical delimiters.</summary>
    private static readonly SearchValues<char> _delimiters = SearchValues.Create("$\\");

    /// <summary>Whether this view is a paragraph already inside a Markdown layout.</summary>
    private readonly bool _inline;

    /// <summary>The retained Markdown layout, preserving unchanged streaming blocks.</summary>
    private readonly MarkdownView _markdown = new();

    /// <summary>Initializes a new instance of the <see cref="MathView"/> class.</summary>
    public MathView()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="MathView"/> class for a Markdown paragraph.</summary>
    /// <param name="source">The paragraph source.</param>
    internal MathView(string source)
    {
        _inline = true;
        Text = source;
    }

    /// <summary>Gets or sets the transcript source.</summary>
    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether this item supports formatting.</summary>
    public bool IsFormatted
    {
        get => GetValue(IsFormattedProperty);
        set => SetValue(IsFormattedProperty, value);
    }

    /// <summary>Gets the inherited rendering preference.</summary>
    /// <param name="control">The owning control.</param>
    /// <returns>Whether mathematics should render.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool GetRenderMath(Control control) => control.GetValue(RenderMathProperty);

    /// <summary>Sets the inherited rendering preference.</summary>
    /// <param name="control">The owning control, usually the application window.</param>
    /// <param name="value">Whether mathematics should render.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void SetRenderMath(Control control, bool value) => control.SetValue(RenderMathProperty, value);

    /// <summary>Checks for supported mathematics with a fast path for ordinary streamed text.</summary>
    /// <param name="source">The source.</param>
    /// <returns>Whether any expression is supported.</returns>
    internal static bool HasMath(string source)
    {
        if (source.AsSpan().IndexOfAny(_delimiters) < 0)
        {
            return false;
        }

        foreach (var fragment in MathDocument.Read(source))
        {
            if (fragment.Expression is not null && MathParser.Parse(fragment.Expression) is not null)
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty || change.Property == IsFormattedProperty || change.Property == RenderMathProperty)
        {
            Show();
        }
    }

    /// <summary>Adds formatted prose without breaking the mathematical baseline.</summary>
    /// <param name="paragraph">The paragraph.</param>
    /// <param name="source">The prose source.</param>
    private static void AddProse(TextBlock paragraph, string source)
    {
        foreach (var span in MarkdownInlines.Read(source))
        {
            if (span.Link.Length > 0)
            {
                paragraph.Inlines!.Add(new InlineUIContainer(new RichText(span)));
                continue;
            }

            var run = new Run(span.Text);
            if ((span.Style & MarkdownStyle.Bold) != 0)
            {
                run.FontWeight = FontWeight.SemiBold;
            }

            if ((span.Style & MarkdownStyle.Italic) != 0)
            {
                run.FontStyle = FontStyle.Italic;
            }

            if ((span.Style & MarkdownStyle.Code) != 0)
            {
                run.FontFamily = new("Cascadia Mono,Consolas,monospace");
            }

            if ((span.Style & MarkdownStyle.Strike) != 0)
            {
                run.TextDecorations = TextDecorations.Strikethrough;
            }

            paragraph.Inlines!.Add(run);
        }
    }

    /// <summary>Rebuilds bounded content when streaming text or preferences change.</summary>
    private void Show()
    {
        var source = Text ?? string.Empty;
        if (!_inline)
        {
            ShowDocument(source);
            return;
        }

        Children.Clear();
        if (!IsFormatted || !GetRenderMath(this) || !HasMath(source))
        {
            Children.Add(new RichText(source, IsFormatted));
            return;
        }

        ShowParagraph(source);
    }

    /// <summary>Retains Markdown blocks while streamed content changes.</summary>
    /// <param name="source">The complete document.</param>
    private void ShowDocument(string source)
    {
        var enabled = IsFormatted && GetRenderMath(this) && HasMath(source);
        _markdown.MathEnabled = enabled;
        _markdown.IsFormatted = IsFormatted;
        _markdown.Text = source;
        if (Children.Count == 0)
        {
            Children.Add(_markdown);
        }

        if (Children.Count > 1)
        {
            Children.RemoveAt(1);
        }

        if (!enabled)
        {
            return;
        }

        var alternative = new SelectableTextBlock { Text = source, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(alternative, "Original message including LaTeX source");
        Children.Add(new Expander { Header = "Message source", Content = alternative, HorizontalAlignment = HorizontalAlignment.Stretch });
    }

    /// <summary>Renders the inline content of one Markdown block.</summary>
    /// <param name="source">The block source.</param>
    private void ShowParagraph(string source)
    {
        TextBlock? paragraph = null;
        foreach (var fragment in MathDocument.Read(source))
        {
            AddFragment(fragment, ref paragraph);
        }
    }

    /// <summary>Adds a source-preserving fragment.</summary>
    /// <param name="fragment">The fragment.</param>
    /// <param name="paragraph">The current inline paragraph.</param>
    private void AddFragment(MathFragment fragment, ref TextBlock? paragraph)
    {
        if (fragment.Expression is null)
        {
            paragraph ??= CreateParagraph();
            AddProse(paragraph, fragment.Source);
            return;
        }

        var node = MathParser.Parse(fragment.Expression);
        if (node is null)
        {
            paragraph ??= CreateParagraph();
            paragraph.Inlines!.Add(new Run(fragment.Source));
            return;
        }

        var formula = MathLayout.Create(node, fragment.IsDisplay ? DisplaySize : InlineSize);
        AutomationProperties.SetName(formula, $"Mathematical expression: {fragment.Expression}");
        ToolTip.SetTip(formula, fragment.Source);
        if (fragment.IsDisplay)
        {
            paragraph = null;
            Children.Add(new ScrollViewer
            {
                Content = formula, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new(0, DisplayGap),
            });
            return;
        }

        paragraph ??= CreateParagraph();
        paragraph.Inlines!.Add(new InlineUIContainer(formula));
    }

    /// <summary>Creates an inline mathematical paragraph.</summary>
    /// <returns>The paragraph.</returns>
    private TextBlock CreateParagraph()
    {
        var paragraph = new TextBlock { TextWrapping = TextWrapping.Wrap, Inlines = new() };
        Children.Add(paragraph);
        return paragraph;
    }
}
