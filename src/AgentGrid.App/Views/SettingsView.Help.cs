// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AgentGrid.App.Views;

/// <summary>Shows local guidance before any optional agent request.</summary>
internal sealed partial class SettingsView
{
    /// <summary>The provider offered for the currently displayed tip.</summary>
    private NodeViewModel? _reader;

    /// <summary>The pending request, owned and disposed by the click handler.</summary>
    private CancellationTokenSource? _advice;

    /// <summary>Shows the current section's built-in guidance offline.</summary>
    /// <param name="sender">Help panel.</param>
    /// <param name="args">Opening event.</param>
    internal void PrepareHelp(object? sender, EventArgs args)
    {
        var topic = (Sections.SelectedItem as TabItem)?.Header as string ?? "General";
        HelpTopic.Text = topic;
        HelpTip.Text = topic switch
        {
            "Orchestrators" => "Put your preferred agent first. Add a second ready agent to take over if the first becomes unavailable or runs out of usage.",
            "Computers" => "Add a trusted computer here. For WSL or SSH, use General → Connections → Remote nodes. Keep pairing credentials private.",
            "Nodes" => "Choose the agent on the intended computer. Check the model, working folder and permission level before assigning work.",
            "This computer" => "Review which agents are shared and limit simultaneous work to leave capacity for your editor and builds.",
            "Scheduled tasks" => "Test the task manually first. Review its project, timing and permissions before scheduling unattended runs.",
            "Imported sessions" => "Review the source and project before continuing a session. Check its history for private data before sharing it.",
            "Notifications" => "Choose when AgentGrid should ask for attention. For phone access, open General → Connections → Mobile devices.",
            _ => "Use Keyboard and accessibility for shortcuts. Under Connections, choose Mobile devices, Remote nodes, Assistant access or Microsoft Teams only when needed.",
        };
        _reader = (DataContext as MainViewModel)?.FindSetupReader();
        HelpAnswer.Text = string.Empty;
        Explain.IsVisible = _reader is not null;
        Explain.IsEnabled = true;
        HelpAgent.Text = _reader is null
            ? "Connect a ready agent in Nodes for additional guidance."
            : $"{_reader.FullName} can explain this tip. Uses provider quota. No settings are sent or changed.";
    }

    /// <summary>Stops pending guidance when the user leaves.</summary>
    /// <param name="sender">Help panel.</param>
    /// <param name="args">Closing event.</param>
    internal void StopHelp(object? sender, EventArgs args)
    {
        _advice?.Cancel();
        _reader = null;
    }

    /// <summary>Asks once and ignores replies from dismissed panels.</summary>
    /// <param name="sender">Request button.</param>
    /// <param name="args">Click event.</param>
    internal async void ExplainSettings(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel main || _reader is null || !Explain.IsEnabled)
        {
            return;
        }

        using var request = new CancellationTokenSource();
        _advice = request;
        Explain.IsEnabled = false;
        HelpAnswer.Text = "Asking for guidance…";
        try
        {
            var answer = await main.ExplainSetupAsync(_reader, HelpTip.Text ?? string.Empty, request.Token);
            if (!request.IsCancellationRequested)
            {
                HelpAnswer.Text = answer;
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // The panel was dismissed.
        }
        catch (Exception error) when (error is InvalidOperationException or IOException)
        {
            if (!request.IsCancellationRequested)
            {
                HelpAnswer.Text = "Agent unavailable. Check the connection and try again.";
            }
        }
        finally
        {
            if (ReferenceEquals(_advice, request))
            {
                _advice = null;
                Explain.IsEnabled = true;
            }
        }
    }
}
