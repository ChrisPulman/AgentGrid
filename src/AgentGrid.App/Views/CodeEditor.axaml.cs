// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;

namespace AgentGrid.App.Views;

/// <summary>Composes native editing behavior with live source-code coloring.</summary>
internal sealed partial class CodeEditor : UserControl
{
    /// <summary>The editable text, bound in both directions by default.</summary>
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<CodeEditor, string?>(nameof(Text), string.Empty, defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Whether text edits are disabled while selection and copy remain available.</summary>
    public static readonly StyledProperty<bool> IsReadOnlyProperty = AvaloniaProperty.Register<CodeEditor, bool>(nameof(IsReadOnly));

    /// <summary>The path used to choose source-code coloring.</summary>
    public static readonly StyledProperty<string?> FilePathProperty = AvaloniaProperty.Register<CodeEditor, string?>(nameof(FilePath));

    /// <summary>Initializes a new instance of the <see cref="CodeEditor"/> class.</summary>
    public CodeEditor() => InitializeComponent();

    /// <summary>Gets or sets the text without replacing the native editor.</summary>
    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    /// <summary>Gets or sets a value indicating whether editing is disabled.</summary>
    public bool IsReadOnly { get => GetValue(IsReadOnlyProperty); set => SetValue(IsReadOnlyProperty, value); }

    /// <summary>Gets or sets the source file path.</summary>
    public string? FilePath { get => GetValue(FilePathProperty); set => SetValue(FilePathProperty, value); }
}
