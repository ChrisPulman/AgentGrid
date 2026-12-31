// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace AgentGrid.App.Views;

/// <summary>Shows microphone status without taking focus from the current editor.</summary>
internal sealed partial class DictationIndicator : Window
{
    /// <summary>The window whose screen hosts the indicator.</summary>
    private Window? _active;

    /// <summary>Initializes a new instance of the <see cref="DictationIndicator"/> class.</summary>
    public DictationIndicator()
    {
        InitializeComponent();
        StopButton.Click += (_, _) => StopRequested?.Invoke(StopButton, EventArgs.Empty);
        CancelButton.Click += (_, _) => CancelRequested?.Invoke(CancelButton, EventArgs.Empty);
        StatusLabel.PointerPressed += (_, args) =>
        {
            if (args.GetCurrentPoint(StatusLabel).Properties.IsLeftButtonPressed)
            {
                BeginMoveDrag(args);
            }
        };
        Opened += (_, _) => Place();
        SizeChanged += (_, _) => Place();
    }

    /// <summary>Raised when the user discards dictation or dismisses instructions.</summary>
    internal event EventHandler? CancelRequested;

    /// <summary>Raised when the user finishes recording.</summary>
    internal event EventHandler? StopRequested;

    /// <summary>Explicitly transfers keyboard focus to setup help when the user requests it.</summary>
    /// <returns>Whether the link received focus.</returns>
    internal bool FocusSetupLink()
    {
        Activated -= RestoreSource;
        Activate();
        return SetupLink.Focus(NavigationMethod.Tab);
    }

    /// <summary>Updates and displays the indicator on the active editor's screen.</summary>
    /// <param name="active">The window containing the editor.</param>
    /// <param name="message">The current recording status or setup instructions.</param>
    /// <param name="phase">The active stage of dictation.</param>
    internal void Present(Window active, string message, DictationPhase phase)
    {
        _active = active;
        RequestedThemeVariant = active.ActualThemeVariant;
        StatusLabel.Text = message;
        RecordingDot.IsVisible = phase == DictationPhase.Recording;
        StopButton.IsVisible = phase == DictationPhase.Recording;
        SetupLink.IsVisible = phase == DictationPhase.Setup;
        var label = phase switch
        {
            DictationPhase.Checking => "Cancel dictation",
            DictationPhase.Recording => "Discard recording",
            _ => "Dismiss dictation status",
        };
        ToolTip.SetTip(CancelButton, label);
        AutomationProperties.SetName(CancelButton, label);
        CancelButton.Content = label;
        Place();
        if (!IsVisible)
        {
            // Some X11 window managers activate the notice despite ShowActivated being false.
            if (OperatingSystem.IsLinux() && active.IsActive)
            {
                Activated += RestoreSource;
            }

            Show();
        }

        if (phase != DictationPhase.Error)
        {
            return;
        }

        const int seconds = 6;
        _ = DispatcherTimer.RunOnce(DismissFeedback, TimeSpan.FromSeconds(seconds));

        void DismissFeedback()
        {
            if (IsVisible && !RecordingDot.IsVisible && !SetupLink.IsVisible)
            {
                Close();
            }
        }
    }

    /// <summary>Returns an unsolicited activation to the editor without changing its focused control.</summary>
    /// <param name="sender">The newly activated notice.</param>
    /// <param name="args">Activation event.</param>
    private void RestoreSource(object? sender, EventArgs args)
    {
        Activated -= RestoreSource;
        if (_active is { IsVisible: true } source)
        {
            source.Activate();
        }
    }

    /// <summary>Positions the pill within the working area, accounting for screen scaling.</summary>
    private void Place()
    {
        if (_active is null || (Screens.ScreenFromWindow(_active) ?? Screens.Primary) is not { } screen)
        {
            return;
        }

        const int inset = 16;
        const int margins = inset + inset;
        const int recordingWidth = 316;
        const int setupWidth = 360;
        const int titleClearance = 48;
        var area = screen.WorkingArea;
        MaxWidth = Math.Max(1, (area.Width / screen.Scaling) - margins);
        Width = Math.Min(SetupLink.IsVisible ? setupWidth : recordingWidth, MaxWidth);
        MaxHeight = Math.Max(1, (area.Height / screen.Scaling) - titleClearance - inset);
        var distance = (int)(inset * screen.Scaling);
        var width = (int)Math.Ceiling(Width * screen.Scaling);
        Position = new(Math.Max(area.X, area.Right - width - distance), area.Y + (int)(titleClearance * screen.Scaling));
    }
}
