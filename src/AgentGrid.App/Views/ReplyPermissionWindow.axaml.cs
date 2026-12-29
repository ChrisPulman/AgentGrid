// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.ViewModels;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using Avalonia.Controls;
using Avalonia.Threading;

namespace AgentGrid.App.Views;

/// <summary>Provides trusted native consent for one embedded app tool request.</summary>
internal sealed partial class ReplyPermissionWindow : Window
{
    /// <summary>Whether the native modal has already closed.</summary>
    private bool _closed;

    /// <summary>Initializes a new instance of the <see cref="ReplyPermissionWindow"/> class.</summary>
    /// <param name="model">The captured request.</param>
    internal ReplyPermissionWindow(ReplyPermissionViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        DenyButton.Click += (_, _) => Close(false);
        AllowButton.Click += (_, _) =>
        {
            if (model.CanAllow)
            {
                Close(true);
            }
        };
        Opened += (_, _) => DenyButton.Focus();
        Closed += (_, _) => _closed = true;
    }

    /// <summary>Reviews and, only after explicit approval, calls one selected paired host.</summary>
    /// <param name="owner">The native owner.</param>
    /// <param name="main">The desktop context.</param>
    /// <param name="project">The active captured project.</param>
    /// <param name="server">The untrusted server name, never a URL.</param>
    /// <param name="request">The full JSON-RPC request.</param>
    /// <param name="token">Cancellation, including the caller's timeout.</param>
    /// <returns>The full JSON-RPC response, or empty on denial or failure.</returns>
    internal static async Task<string> ReviewAsync(Window owner, MainViewModel main, ProjectInfo project, string server, string request, CancellationToken token)
    {
        if (token.IsCancellationRequested || project.Id == Guid.Empty || project.Id != main.Projects.Selected.Info.Id || !ReplyPermissionViewModel.Validate(server, request))
        {
            return string.Empty;
        }

        var folders = new Dictionary<string, string>();
        foreach (var host in main.Hosts)
        {
            const int prefix = 8;
            folders.Add($"{host.Name} · {host.Saved.Id.ToString("N")[..prefix]}", project.FindFolder(host.Saved.Id));
        }

        var model = new ReplyPermissionViewModel(project, main.OnlineNodes, folders, server, request);
        var dialog = new ReplyPermissionWindow(model);
        var review = dialog.ShowDialog<bool>(owner);
        await using var cancellation = token.UnsafeRegister(static state => Dispatcher.UIThread.Post(CloseCancelled, state), dialog);
        if (!await review || token.IsCancellationRequested || project.Id != main.Projects.Selected.Info.Id)
        {
            model.Deny();
            return string.Empty;
        }

        return await model.AllowAsync(ReplyToolClient.CallAsync, token);
    }

    /// <summary>Closes a cancelled modal only while it is still open.</summary>
    /// <param name="state">The pending permission dialog.</param>
    private static void CloseCancelled(object? state)
    {
        if (state is ReplyPermissionWindow { _closed: false } window)
        {
            window.Close(false);
        }
    }
}
