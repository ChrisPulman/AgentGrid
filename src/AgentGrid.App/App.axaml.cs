// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Core;
using AgentGrid.Engine.Hosting;
using AgentGrid.Engine.Updates;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.App;

/// <summary>Is the desktop application.</summary>
internal sealed class App : Application, IDisposable
{
    /// <summary>Ends what watches over the program.</summary>
    private readonly CancellationTokenSource _ending = new();

    /// <summary>Whether everything that runs in the background has stopped.</summary>
    private bool _isStopped;

    /// <summary>The check of a version that is new here.</summary>
    private Task _proof = Task.CompletedTask;

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => _ending.Dispose();

    /// <inheritdoc/>
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <inheritdoc/>
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _ = BeginAsync(desktop);
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Keeps a version that has just been installed when it works, and goes back to the old one when it does not.</summary>
    /// <param name="program">The program folder.</param>
    /// <param name="restart">Starts this program again.</param>
    /// <param name="cancellationToken">Ends with the program.</param>
    /// <returns>A task that ends when that is decided.</returns>
    private static async Task ProveAsync(ProgramFolder program, ProgramRestart restart, CancellationToken cancellationToken)
    {
        try
        {
            await Trial.RunAsync(program, AgentGridPaths.Node, cancellationToken);
        }
        catch (InvalidOperationException exception)
        {
            if (await program.ReturnAsync(exception.Message))
            {
                restart.Request();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            // The next start of the program tries it again.
            System.Diagnostics.Trace.TraceInformation(exception.Message);
        }
    }

    /// <summary>Connects to the node of this machine, or runs it.</summary>
    /// <param name="setup">How this program can be updated, or <see langword="null"/> when it cannot.</param>
    /// <returns>The node, or <see langword="null"/> when it does not start.</returns>
    private static LocalNode? OpenNode(UpdateSetup? setup)
    {
        try
        {
            return LocalNode.Open(setup);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or System.Net.Sockets.SocketException)
        {
            // The master still works with other hosts.
            System.Diagnostics.Trace.TraceError(exception.Message);
            return null;
        }
    }

    /// <summary>Finishes an update that was interrupted, and starts the program.</summary>
    /// <param name="desktop">The desktop.</param>
    /// <returns>A task that ends before the window is there.</returns>
    private async Task BeginAsync(IClassicDesktopStyleApplicationLifetime desktop)
    {
        // Whoever runs the node also looks after its programs. That is somebody else when the node is there already.
        var program = new ProgramFolder(ProgramRestart.Program, TimeProvider.System);
        var start = NodeHost.IsRunning(AgentGridPaths.Node) ? ProgramStart.Normal : await program.BeginAsync();
        Dispatcher.UIThread.Post(
            static state =>
            {
                var (app, desktop, program, start) = ((App, IClassicDesktopStyleApplicationLifetime, ProgramFolder, ProgramStart))state!;
                app.Start(desktop, program, start);
            },
            (this, desktop, program, start));
    }

    /// <summary>Stops everything that runs in the background and closes the program.</summary>
    /// <param name="desktop">The desktop.</param>
    /// <param name="main">The master.</param>
    /// <param name="local">This machine's node.</param>
    /// <param name="restarts">Whether the program starts again.</param>
    /// <returns>A task that ends when the program may close.</returns>
    private async Task StopAsync(IClassicDesktopStyleApplicationLifetime desktop, MainViewModel main, LocalNode? local, bool restarts)
    {
        if (_ending.IsCancellationRequested)
        {
            return;
        }

        var isMinimized = desktop.MainWindow is { WindowState: WindowState.Minimized };
        await _ending.CancelAsync();
        await _proof;
        desktop.MainWindow?.Hide();
        await main.DisposeAsync();
        if (local is not null)
        {
            // This also puts another version in the place of the program when one is ready.
            await local.DisposeAsync();
        }

        if (restarts)
        {
            ProgramRestart.Start(isMinimized);
        }

        _isStopped = true;
        desktop.Shutdown();
    }

    /// <summary>Starts the program again when another version has taken its place.</summary>
    /// <param name="desktop">The desktop.</param>
    /// <param name="main">The master.</param>
    /// <param name="local">This machine's node.</param>
    /// <param name="restart">Knows when that is.</param>
    /// <returns>A task that ends with the program.</returns>
    private async Task WatchAsync(IClassicDesktopStyleApplicationLifetime desktop, MainViewModel main, LocalNode? local, ProgramRestart restart)
    {
        try
        {
            await restart.WatchAsync(local?.Replaced ?? Task.Delay(Timeout.Infinite), local is { IsEmbedded: true }, main.OwnUpdate.Refresh, _ending.Token);
            await StopAsync(desktop, main, local, restarts: true);
        }
        catch (OperationCanceledException) when (_ending.IsCancellationRequested)
        {
            // The user has closed the program.
        }
    }

    /// <summary>Creates the parts of the program and shows the window.</summary>
    /// <param name="desktop">The desktop.</param>
    /// <param name="program">The program folder.</param>
    /// <param name="start">How the program goes on after its last update.</param>
    private void Start(IClassicDesktopStyleApplicationLifetime desktop, ProgramFolder program, ProgramStart start)
    {
        if (start == ProgramStart.Restart)
        {
            ProgramRestart.Start(isMinimized: false);
            desktop.Shutdown();
            return;
        }

        var store = new MasterStore(AgentGridPaths.Master);
        var settings = store.Load();
        var themes = new ThemeService(this, settings.Theme);
        var presence = new Presence(TimeProvider.System);
        var restart = new ProgramRestart(() => program.IsReplaced, () => presence.IsAway);
        var local = OpenNode(UpdateSetup.Create(program, isService: false, () => presence.IsAway));
        var library = Task.Run(() => UpdateLibrary.Load(program.Location, store.UpdatesPath));
        var main = new MainViewModel(store, settings, themes, local, AvaloniaScheduler.Instance, library, restart);
        presence.HasDraft = () => main.Composer.HasDraft || main.IsSending || main.IsPairing;
        var window = new MainWindow { DataContext = main, Presence = presence };
        window.WindowState = desktop.Args is [ProgramRestart.Minimized] ? WindowState.Minimized : window.WindowState;
        desktop.MainWindow = window;
        if (OperatingSystem.IsWindows())
        {
            ShutdownHold.Attach(window, () => main.HoldsShutdown);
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
            _ = StopAsync(desktop, main, local, restarts: false);
        };
        window.Show();
        _ = WatchAsync(desktop, main, local, restart);
        if (start == ProgramStart.Trial)
        {
            _proof = ProveAsync(program, restart, _ending.Token);
        }
    }
}
