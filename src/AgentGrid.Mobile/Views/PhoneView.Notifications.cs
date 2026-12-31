// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using AgentGrid.Mobile.Client;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace AgentGrid.Mobile.Views;

/// <summary>Configures Android push independently of pairing or Android notification consent.</summary>
internal sealed partial class PhoneView
{
    /// <summary>Tracks the notification panel across task refreshes.</summary>
    private bool _notificationsOpen;

    /// <summary>Last local setup result, kept separate from polling status.</summary>
    private string _alertMessage = string.Empty;

    /// <summary>Current local feedback.</summary>
    private TextBlock _alertNotice = Label(string.Empty, Size14, Accent);

    /// <summary>Checks for malformed JSON or unavailable phone storage.</summary>
    /// <param name="error">The import error.</param>
    /// <returns>Whether a new file can be requested.</returns>
    private static bool ImportFailed(Exception error) =>
        error is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException or KeyNotFoundException or InvalidDataException;

    /// <summary>Shows a single entry point for Android configuration and consent.</summary>
    private void Notifications()
    {
        if (_session.Grants is { Alerts: false })
        {
            return;
        }

        var enable = Action("Enable alerts", PhoneAction.Alerts, () => EnableAlertsRequested?.Invoke(this, EventArgs.Empty));
        if (_androidFolder is null)
        {
            _body.Children.Add(enable);
            return;
        }

        var content = new StackPanel { Spacing = Size12 };
        content.Children.Add(Label("Use the same Firebase project as the Master. In Firebase project settings, register com.chrispulman.agentgrid and download google-services.json.", Size14));
        content.Children.Add(Label("Keep the private service account file on the Master. Use only the Android client file here.", Size14, Muted));
        content.Children.Add(Action("Choose google-services.json", PhoneAction.File, () => Run(ImportFirebaseAsync)));
        _alertNotice = Label(_alertMessage, Size14, Accent);
        content.Children.Add(_alertNotice);
        content.Children.Add(enable);
        var panel = new Expander { Header = "Notifications", Content = content, IsExpanded = _notificationsOpen, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        panel.Expanded += (_, _) => _notificationsOpen = true;
        panel.Collapsed += (_, _) => _notificationsOpen = false;
        _body.Children.Add(panel);
    }

    /// <summary>Imports the standard Android client configuration after a deliberate file selection.</summary>
    /// <param name="token">The attached view lifetime.</param>
    /// <returns>The file selection and import operation.</returns>
    private async Task ImportFirebaseAsync(CancellationToken token)
    {
        if (_androidFolder is null || TopLevel.GetTopLevel(this)?.StorageProvider is not { CanOpen: true } storage)
        {
            AlertStatus("File selection is unavailable. Open AgentGrid on your phone and try again.");
            return;
        }

        try
        {
            var selected = await storage.OpenFilePickerAsync(new()
            {
                Title = "Choose google-services.json",
                FileTypeFilter = [new("Firebase Android client") { Patterns = ["*.json"], MimeTypes = ["application/json", "text/plain"] }],
            });
            if (selected.Count == 0)
            {
                return;
            }

            using var file = selected[0];
            await using var stream = await file.OpenReadAsync();
            var project = await FirebaseClientSettings.ImportAsync(stream, _androidFolder, token);
            AlertStatus(project.Length > 0
                ? $"Saved project {project}. Tap Enable alerts. If you changed projects, restart the app first."
                : "Choose the Android google-services.json for com.chrispulman.agentgrid. Keep service account keys on the Master.");
        }
        catch (Exception error) when (ImportFailed(error))
        {
            AlertStatus("Could not import the file. Check the Android app registration and download google-services.json again.");
        }
    }
}
