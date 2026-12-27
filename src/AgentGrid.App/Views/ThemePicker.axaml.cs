// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace AgentGrid.App.Views;

/// <summary>Lets the user follow the system or choose the light or dark theme.</summary>
internal sealed partial class ThemePicker : UserControl
{
    /// <summary>The property behind <see cref="Orientation"/>.</summary>
    public static readonly StyledProperty<Orientation> OrientationProperty = AvaloniaProperty.Register<ThemePicker, Orientation>(nameof(Orientation));

    /// <summary>Initializes a new instance of the <see cref="ThemePicker"/> class.</summary>
    public ThemePicker() => InitializeComponent();

    /// <summary>Gets or sets whether the buttons stand next to each other or above each other.</summary>
    public Orientation Orientation
    {
        get => GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }
}
