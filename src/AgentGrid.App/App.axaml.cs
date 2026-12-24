// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.App;

/// <summary>Is the desktop application.</summary>
internal sealed class App : Application
{
    /// <summary>Whether everything that runs in the background has stopped.</summary>
    private bool _isStopped;

    /// <inheritdoc/>
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <inheritdoc/>
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Start(desktop);
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Stops everything that runs in the background and closes the program.</summary>
    /// <param name="desktop">The desktop.</param>
    /// <param name="main">The master.</param>
    /// <param name="local">This machine's node.</param>
    /// <returns>A task that ends when the program may close.</returns>
    private async Task StopAsync(IClassicDesktopStyleApplicationLifetime desktop, MainViewModel main, LocalNode? local)
    {
        await main.DisposeAsync();
        if (local is not null)
        {
            await local.DisposeAsync();
        }

        _isStopped = true;
        desktop.Shutdown();
    }

    /// <summary>Creates the parts of the program and shows the window.</summary>
    /// <param name="desktop">The desktop.</param>
    private void Start(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var store = new MasterStore(AgentGridPaths.Master);
        var settings = store.Load();
        var themes = new ThemeService(this, settings.Theme);
        LocalNode? local = null;
        try
        {
            local = LocalNode.Open();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or System.Net.Sockets.SocketException)
        {
            // The master still works with other hosts.
            System.Diagnostics.Trace.TraceError(exception.Message);
        }

        var main = new MainViewModel(store, settings, themes, local, AvaloniaScheduler.Instance);
        desktop.MainWindow = new MainWindow { DataContext = main };
        if (OperatingSystem.IsWindows())
        {
            ShutdownHold.Attach(desktop.MainWindow, () => main.HoldsShutdown);
        }

        desktop.ShutdownRequested += (_, args) =>
        {
            if (_isStopped || (OperatingSystem.IsMacOS() && !main.HoldsShutdown))
            {
                // A Mac that is being turned off would stop doing that. Tasks are always saved, so an idle AgentGrid can just end.
                return;
            }

            // The node must stop before the process ends, so that tasks are saved.
            args.Cancel = true;
            desktop.MainWindow?.Hide();
            _ = StopAsync(desktop, main, local);
        };
    }
}
