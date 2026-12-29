// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

namespace AgentGrid.App.Views;

/// <summary>Shows an execution operating system with its readiness color and optional cloud badge.</summary>
internal sealed partial class PlatformIcon : UserControl
{
    /// <summary>The operating system property.</summary>
    public static readonly StyledProperty<string> PlatformProperty = AvaloniaProperty.Register<PlatformIcon, string>(nameof(Platform), "Unknown");

    /// <summary>The readiness property.</summary>
    public static readonly StyledProperty<Tone> ToneProperty = AvaloniaProperty.Register<PlatformIcon, Tone>(nameof(Tone));

    /// <summary>The hosted execution property.</summary>
    public static readonly StyledProperty<bool> IsHostedProperty = AvaloniaProperty.Register<PlatformIcon, bool>(nameof(IsHosted));

    /// <summary>Initializes a new instance of the <see cref="PlatformIcon"/> class.</summary>
    public PlatformIcon()
    {
        InitializeComponent();
        Refresh();
    }

    /// <summary>Gets or sets the execution operating system.</summary>
    public string Platform { get => GetValue(PlatformProperty); set => SetValue(PlatformProperty, value); }

    /// <summary>Gets or sets the readiness.</summary>
    public Tone Tone { get => GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    /// <summary>Gets or sets whether execution is hosted.</summary>
    public bool IsHosted { get => GetValue(IsHostedProperty); set => SetValue(IsHostedProperty, value); }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PlatformProperty || change.Property == ToneProperty || change.Property == IsHostedProperty)
        {
            Refresh();
        }
    }

    /// <summary>Updates the vector, accessible name and readiness.</summary>
    private void Refresh()
    {
        if (OperatingSystemIcon is null || CloudBadge is null)
        {
            return;
        }

        // Separate silhouettes stay recognizable without relying on color or a platform font.
        OperatingSystemIcon.Data = Geometry.Parse(Platform switch
        {
            "Windows" => "M 0,2 L 9,0.7 V 9 H 0 Z M 11,0.5 L 22,-1 V 9 H 11 Z M 0,11 H 9 V 19.3 L 0,18 Z M 11,11 H 22 V 21 L 11,19.5 Z",
            "Linux" => "M 9,1 C 5,1 5,5 5,8 C 3,10 2,14 3,17 L 0,20 L 7,21 L 10,19 L 13,21 L 20,20 L 17,17 C 18,14 17,10 15,8 C 15,4 14,1 11,1 Z "
                + "M 7,5 A 1,1 0 1 1 7,7 A 1,1 0 1 1 7,5 M 12,5 A 1,1 0 1 1 12,7 A 1,1 0 1 1 12,5 M 7,9 L 10,7 L 13,9 L 10,11 Z "
                + "M 6,12 Q 10,9 14,12 L 15,17 Q 10,20 5,17 Z",
            "macOS" => "M 12,5 C 12,2 15,0 17,0 C 17,3 15,5 12,5 Z M 12,7 C 8,4 2,6 2,12 C 2,17 6,23 9,22 C 12,20 13,22 16,22 C 19,21 21,17 21,16 C 16,14 16,9 20,7 C 17,4 14,6 12,7 Z",
            _ => "M 2,1 H 20 V 16 H 13 V 19 H 17 V 21 H 5 V 19 H 9 V 16 H 2 Z M 4,3 V 14 H 18 V 3 Z "
                + "M 9,5 Q 14,3 15,7 Q 15,9 12,10 V 11 H 10 V 9 Q 13,8 13,7 Q 13,5 10,7 Z M 10,12 H 12 V 13 H 10 Z",
        });
        CloudBadge.IsVisible = IsHosted;
        StatusDot.Mark(PseudoClasses, Tone);
        var readiness = Tone switch
        {
            Tone.Good => "Ready",
            Tone.Busy => "Busy",
            Tone.Warning => "Needs attention",
            Tone.Bad => "Unavailable",
            _ => "Offline or checking",
        };
        var description = $"{Platform}{(IsHosted ? ", cloud hosted" : string.Empty)}, {readiness}";
        ToolTip.SetTip(this, description);
        AutomationProperties.SetName(this, description);
    }
}
