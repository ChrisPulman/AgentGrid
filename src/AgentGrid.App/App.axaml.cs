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
using ReactiveUI.Primitives.Concurrency;

namespace AgentGrid.App;

/// <summary>Is the desktop application.</summary>
internal sealed class App : Application, IDisposable
{
    /// <summary>How long the service may take to run the node of this computer again after an update. Windows waits up to a minute before it starts the service.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(90);

    /// <summary>How often to look for it.</summary>
    private static readonly TimeSpan _interval = TimeSpan.FromMilliseconds(250);

    /// <summary>Ends what watches over the program.</summary>
    private readonly CancellationTokenSource _ending = new();

    /// <summary>Whether everything that runs in the background has stopped.</summary>
    private bool _isStopped;

    /// <summary>The check of a version that is new here.</summary>
    private Task _proof = Task.CompletedTask;

    /// <summary>Gets the program folder.</summary>
    internal ProgramFolder Folder { get; init; } = new(ProgramRestart.Program, TimeProvider.System);

    /// <summary>Gets how the program goes on after its last update.</summary>
    internal ProgramStart Began { get; init; }

    /// <summary>Gets a value indicating whether the window of the next version stays out of the way, or <see langword="null"/> when none follows this one.</summary>
    internal bool? Next { get; private set; }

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
            Start(desktop);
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
            var problem = await FindProblemAsync(program, cancellationToken);
            if (problem.Length > 0 && await program.ReturnAsync(problem))
            {
                restart.Request();
            }
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or OperationCanceledException)
        {
            // The next start of the program tries it again.
            System.Diagnostics.Trace.TraceInformation(exception.Message);
        }
    }

    /// <summary>Checks a version that has just been installed.</summary>
    /// <param name="program">The program folder.</param>
    /// <param name="cancellationToken">Ends with the program.</param>
    /// <returns>What is wrong with it, or an empty string.</returns>
    private static async Task<string> FindProblemAsync(ProgramFolder program, CancellationToken cancellationToken)
    {
        try
        {
            await Trial.RunAsync(program, AgentGridPaths.Node, cancellationToken);
            return string.Empty;
        }
        catch (InvalidOperationException exception)
        {
            return exception.Message;
        }
    }

    /// <summary>Waits until another program runs the node of this computer again. This program would take the node away from it otherwise.</summary>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>A task that ends when the node is there, or does not come back.</returns>
    private static async Task WaitForNodeAsync(CancellationToken cancellationToken)
    {
        var start = TimeProvider.System.GetTimestamp();
        while (!NodeHost.IsRunning(AgentGridPaths.Node) && TimeProvider.System.GetElapsedTime(start) < _patience)
        {
            await Task.Delay(_interval, cancellationToken);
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
        await _proof.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        desktop.MainWindow?.Hide();
        await main.DisposeAsync();
        if (local is not null)
        {
            // This also puts another version in the place of the program when one is ready.
            await local.DisposeAsync();
        }

        // The main program starts the next version once the desktop has let this one go.
        Next = restarts ? isMinimized : null;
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
            if (local is { IsEmbedded: false })
            {
                await WaitForNodeAsync(_ending.Token);
            }

            await StopAsync(desktop, main, local, restarts: true);
        }
        catch (OperationCanceledException) when (_ending.IsCancellationRequested)
        {
            // The user has closed the program.
        }
    }

    /// <summary>Creates the parts of the program and shows the window.</summary>
    /// <param name="desktop">The desktop.</param>
    private void Start(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var store = new MasterStore(AgentGridPaths.Master);
        var settings = store.Load();
        var themes = new ThemeService(this, settings.Theme);
        var presence = new Presence(TimeProvider.System);
        var restart = new ProgramRestart(() => Folder.IsReplaced, () => presence.IsAway && NodeHost.IsRunning(AgentGridPaths.Node));
        var local = OpenNode(UpdateSetup.Create(Folder, isService: false, () => presence.IsAway));
        var library = Task.Run(() => UpdateLibrary.Load(Folder.Location, store.UpdatesPath));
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
        if (Began == ProgramStart.Trial)
        {
            _proof = ProveAsync(Folder, restart, _ending.Token);
        }
    }
}
