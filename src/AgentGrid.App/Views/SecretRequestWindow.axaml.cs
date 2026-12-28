// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.Core.Contracts;
using AgentGrid.Core.Security;
using Avalonia.Controls;

namespace AgentGrid.App.Views;

/// <summary>Builds a request marker without ever reading the underlying credential.</summary>
internal sealed partial class SecretRequestWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="SecretRequestWindow"/> class.</summary>
    /// <param name="project">The selected project.</param>
    internal SecretRequestWindow(ProjectInfo project)
    {
        InitializeComponent();
        Scope.Text = project.Id == Guid.Empty ? "Select a saved project first." : project.Name;
        AliasBox.IsEnabled = project.Id != Guid.Empty;
        AliasBox.TextChanged += (_, _) => Review(project.Id);
        InsertButton.Click += (_, _) => Close(Marker());
        CancelButton.Click += (_, _) => Close();
        Review(project.Id);
    }

    /// <summary>Builds the name-only marker for the prompt.</summary>
    /// <returns>The public reference.</returns>
    private string Marker() => $"{{{{secret:AGENTGRID_SECRET_{AliasBox.Text}}}}}";

    /// <summary>Previews valid names and a host-side example.</summary>
    /// <param name="project">The pinned project identifier.</param>
    private void Review(Guid project)
    {
        var suffix = AliasBox.Text ?? string.Empty;
        var valid = suffix.Length > 0 && !DraftSecrets.Contains(suffix) && !Array.Exists(suffix.ToCharArray(), static c => !(char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_'));
        InsertButton.IsEnabled = valid && project != Guid.Empty;
        Hint.Text = valid ? Marker() : "Use uppercase letters, digits and underscores. Never paste a credential.";
        Example.Text = project == Guid.Empty ? "No project selected." : $"agentgrid-node secrets allow {project} AGENTGRID_SECRET_{(valid ? suffix : "DOCS")} keychain project-docs 15";
    }
}
