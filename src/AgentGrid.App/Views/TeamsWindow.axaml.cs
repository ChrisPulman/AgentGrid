// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace AgentGrid.App.Views;

/// <summary>Guided setup for session-only Teams access.</summary>
internal sealed partial class TeamsWindow : Window
{
    /// <summary>Master-owned session.</summary>
    private readonly TeamsViewModel _model;

    /// <summary>Initializes a new instance of the <see cref="TeamsWindow"/> class.</summary>
    /// <param name="model">Master-owned session model.</param>
    internal TeamsWindow(TeamsViewModel model)
    {
        _model = model;
        InitializeComponent();
        DataContext = model;
    }

    /// <summary>Handles the OnAdd action.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnAdd(object? sender, RoutedEventArgs args) => _model.AddGrant();

    /// <summary>Handles the OnConnect action.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnConnect(object? sender, RoutedEventArgs args) => _model.Connect();

    /// <summary>Handles the OnDisconnect action.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnDisconnect(object? sender, RoutedEventArgs args) => _model.Disconnect();

    /// <summary>Handles the OnClose action.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnClose(object? sender, RoutedEventArgs args) => Close();

    /// <summary>Handles the OnRemove action.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click details.</param>
    internal void OnRemove(object? sender, RoutedEventArgs args)
    {
        if (sender is Button { DataContext: TeamsGrantRow row })
        {
            _model.RemoveGrant(row);
        }
    }

    /// <summary>Handles the CheckRelay setup action.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnCheckRelay(object? sender, RoutedEventArgs args) => _ = _model.DiscoverAsync(false);

    /// <summary>Handles the Account setup action.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnAccount(object? sender, RoutedEventArgs args) => _ = _model.DiscoverAsync(true);

    /// <summary>Handles the Generate setup action.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnGenerate(object? sender, RoutedEventArgs args) => _model.GenerateKey();

    /// <summary>Handles the Package setup action.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnPackage(object? sender, RoutedEventArgs args) => _ = ExportAsync(false);

    /// <summary>Handles the Template setup action.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnTemplate(object? sender, RoutedEventArgs args) => _ = ExportAsync(true);

    /// <summary>Saves a self-contained source kit for administrators.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click details.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void OnKit(object? sender, RoutedEventArgs args) => _ = ExportAsync(false, true);

    /// <summary>Copies only on an explicit request.</summary>
    /// <param name="sender">Action control.</param>
    /// <param name="args">Click details.</param>
    internal async void OnCopyKey(object? sender, RoutedEventArgs args)
    {
        if (_model.Key.Length == 0 || Clipboard is not { } clipboard)
        {
            _model.Report("Generate a relay credential and check clipboard access first.");
            return;
        }

        try
        {
            await clipboard.SetTextAsync(_model.Key);
            _model.Report("Credential copied. Store it privately in Teams__MasterKey and clear your clipboard.");
        }
        catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
        {
            _model.Report("Clipboard unavailable. Check clipboard access.");
        }
    }

    /// <summary>Chooses a descriptive export file name.</summary>
    /// <param name="bot">Azure template.</param>
    /// <param name="kit">Relay kit.</param>
    /// <returns>Suggested name.</returns>
    private static string FileName(bool bot, bool kit)
    {
        if (kit)
        {
            return "AgentGrid.Relay.zip";
        }

        return bot ? "AgentGrid.Bot.json" : "AgentGrid.zip";
    }

    /// <summary>Exports a reviewed installation file without contacting Microsoft.</summary>
    /// <param name="bot">Whether to prepare the Azure template.</param>
    /// <param name="kit">Whether to export the standalone relay.</param>
    /// <returns>The save operation.</returns>
    private async Task ExportAsync(bool bot, bool kit = false)
    {
        try
        {
            var bytes = kit ? _model.BuildKit() : _model.BuildFile(bot);
            var name = FileName(bot, kit);
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = bot ? "Save Azure Bot template" : "Save Teams app",
                SuggestedFileName = name,
                DefaultExtension = Path.GetExtension(name).TrimStart('.'),
                ShowOverwritePrompt = true,
            });
            if (file?.TryGetLocalPath() is { } path)
            {
                await File.WriteAllBytesAsync(path, bytes);
                _model.Report($"Saved {name}. Follow the instructions in setup to continue.");
            }
        }
        catch (ArgumentException error)
        {
            _model.Report(error.Message);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException or NotSupportedException or OperationCanceledException)
        {
            _model.Report("Could not save the installation file. Choose a writable local folder.");
        }
    }
}
