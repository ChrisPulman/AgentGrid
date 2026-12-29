// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Themes.Fluent;

namespace AgentGrid.App.Services.Remote;

/// <summary>Hosts a single SSH password dialog without starting the Master or its services.</summary>
/// <param name="profile">The selected SSH profile.</param>
/// <param name="prompt">The sanitized OpenSSH request.</param>
internal sealed class RemoteAskPassApp(string profile, string prompt) : Application
{
    /// <summary>Largest secret accepted by the input control.</summary>
    private const int MaximumSecret = 8192;

    /// <summary>Dialog width in device independent pixels.</summary>
    private const int DialogWidth = 480;

    /// <summary>Space around the form.</summary>
    private const int FormMargin = 24;

    /// <summary>Space between fields.</summary>
    private const int FieldSpacing = 16;

    /// <summary>Authentication heading font size.</summary>
    private const int HeadingSize = 22;

    /// <summary>Supporting text font size.</summary>
    private const int DetailSize = 12;

    /// <summary>Space between action buttons.</summary>
    private const int ActionSpacing = 8;

    /// <summary>Gets the response only after explicit confirmation.</summary>
    internal string? Answer { get; private set; }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public override void Initialize() => Styles.Add(new FluentTheme());

    /// <inheritdoc/>
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            desktop.MainWindow = CreateDialog();
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Builds the accessible, masked response form.</summary>
    /// <returns>The short-lived authentication window.</returns>
    internal Window CreateDialog()
    {
        var secret = new TextBox { PasswordChar = '●', MaxLength = MaximumSecret, PlaceholderText = "Password or key passphrase" };
        AutomationProperties.SetName(secret, "SSH password or key passphrase");
        var accept = PromptAction("Authenticate", "M2,10 H5 V7 A5,5 0 0 1 15,7 V10 H18 V20 H2 Z M7,10 H13 V7 A3,3 0 0 0 7,7 Z");
        accept.IsDefault = true;
        var cancel = PromptAction("Cancel", "M2,4 L4,2 10,8 16,2 18,4 12,10 18,16 16,18 10,12 4,18 2,16 8,10 Z");
        cancel.IsCancel = true;
        var window = new Window
        {
            Title = "SSH authentication · AgentGrid",
            Width = DialogWidth,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new StackPanel
            {
                Margin = new(FormMargin),
                Spacing = FieldSpacing,
                Children =
                {
                    new TextBlock { Text = "Authenticate SSH connection", FontSize = HeadingSize, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = profile, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap },
                    secret,
                    new TextBlock { Text = "Your response is sent to OpenSSH for this connection.", TextWrapping = TextWrapping.Wrap, FontSize = DetailSize },
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = ActionSpacing, Children = { cancel, accept } },
                },
            },
        };
        accept.Click += (_, _) =>
        {
            Answer = secret.Text ?? string.Empty;
            secret.Text = string.Empty;
            window.Close();
        };
        cancel.Click += (_, _) => window.Close();
        window.Closed += (_, _) => secret.Text = string.Empty;
        window.Opened += (_, _) => secret.Focus();
        return window;
    }

    /// <summary>Builds an action without loading the full Master theme.</summary>
    /// <param name="text">The visible label.</param>
    /// <param name="path">The action symbol.</param>
    /// <returns>The labelled button.</returns>
    private static Button PromptAction(string text, string path)
    {
        const int size = 16;
        const int gap = 8;
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = gap };
        panel.Children.Add(new PathIcon { Width = size, Height = size, Data = Geometry.Parse(path) });
        panel.Children.Add(new TextBlock { Text = text });
        var button = new Button { Content = panel };
        AutomationProperties.SetName(button, text);
        ToolTip.SetTip(button, text);
        return button;
    }
}
