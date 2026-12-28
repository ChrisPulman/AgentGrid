// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace AgentGrid.App.Services;

/// <summary>Compiled reduced motion styles, safe for trimming and native AOT.</summary>
internal sealed class MotionStyles : Styles
{
    /// <summary>Initializes a new instance of the <see cref="MotionStyles"/> class.</summary>
    public MotionStyles() => InitializeComponent();

    /// <summary>Loads the compiled styles.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);
}
