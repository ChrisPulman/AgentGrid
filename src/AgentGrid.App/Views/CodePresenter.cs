// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Utilities;

namespace AgentGrid.App.Views;

/// <summary>Adds source coloring to the native text layout without intercepting editing or input.</summary>
internal sealed class CodePresenter : TextPresenter
{
    /// <summary>The file path that selects the syntax.</summary>
    public static readonly StyledProperty<string?> FilePathProperty = AvaloniaProperty.Register<CodePresenter, string?>(nameof(FilePath));

    /// <summary>The text used by the cached lexical spans.</summary>
    private string? _coloredText;

    /// <summary>The path used by the cached lexical spans.</summary>
    private string? _coloredPath;

    /// <summary>The reusable spans for caret-only layout changes.</summary>
    private CodeToken[] _tokens = [];

    /// <summary>Initializes a new instance of the <see cref="CodePresenter"/> class.</summary>
    public CodePresenter() => ActualThemeVariantChanged += OnThemeChanged;

    /// <summary>Gets or sets the path used for syntax selection.</summary>
    public string? FilePath { get => GetValue(FilePathProperty); set => SetValue(FilePathProperty, value); }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FilePathProperty)
        {
            InvalidateTextLayout();
        }
    }

    /// <inheritdoc/>
    protected override TextLayout CreateTextLayout()
    {
        if (!string.IsNullOrEmpty(PreeditText) || SelectionStart != SelectionEnd)
        {
            return base.CreateTextLayout();
        }

        if (_coloredText != Text || _coloredPath != FilePath)
        {
            _coloredText = Text;
            _coloredPath = FilePath;
            _tokens = CodeSyntax.Tokens(Text ?? string.Empty, FilePath);
        }

        if (_tokens.Length == 0)
        {
            return base.CreateTextLayout();
        }

        var typeface = new Typeface(FontFamily, FontStyle, FontWeight, FontStretch);
        var spans = new ValueSpan<TextRunProperties>[_tokens.Length];
        for (var index = 0; index < _tokens.Length; index++)
        {
            var token = _tokens[index];
            var properties = new GenericTextRunProperties(typeface, FontSize, foregroundBrush: Brush(token.Kind), fontFeatures: FontFeatures);
            spans[index] = new(token.Start, token.Length, properties);
        }

        return new(Text, typeface, FontSize, Foreground, textWrapping: TextWrapping, lineHeight: LineHeight, letterSpacing: LetterSpacing, fontFeatures: FontFeatures, textStyleOverrides: spans);
    }

    /// <summary>Rebuilds syntax brushes when the inherited theme changes.</summary>
    /// <param name="sender">The presenter.</param>
    /// <param name="args">The theme notification.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void OnThemeChanged(object? sender, EventArgs args) => InvalidateTextLayout();

    /// <summary>Resolves colors from the app palette in the current theme.</summary>
    /// <param name="kind">The source token kind.</param>
    /// <returns>The theme-aware syntax color.</returns>
    private IBrush? Brush(CodeTokenKind kind)
    {
        var key = kind switch
        {
            CodeTokenKind.Comment => "QuietBrush",
            CodeTokenKind.String => "GoodBrush",
            CodeTokenKind.Number => "WarningBrush",
            _ => "AccentBrush",
        };
        return this.TryFindResource(key, ActualThemeVariant, out var resource) && resource is IBrush brush ? brush : Foreground;
    }
}
