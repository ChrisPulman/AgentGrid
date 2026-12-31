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
    /// <summary>How long the service may take to run the node of this computer again after an update. Windows waits up to a minute before it starts the service.</summary>
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(90);

    /// <summary>How often to look for it.</summary>
    private static readonly TimeSpan _interval = TimeSpan.FromMilliseconds(250);

    /// <summary>How long the node may take to stop when the system ends the program.</summary>
    private static readonly TimeSpan _finishTime = TimeSpan.FromSeconds(30);

    /// <summary>Ends what watches over the program.</summary>
    private readonly CancellationTokenSource _ending = new();

    /// <summary>Not zero once everything that runs in the background has stopped, or stops because the system ends the program.</summary>
    private int _stopped;

    /// <summary>The check of a version that is new here.</summary>
    private Task _proof = Task.CompletedTask;

    /// <summary>Stops the node of this machine when this program runs it. This also puts another version in the place of the program when one is ready.</summary>
    private Func<ValueTask> _stopNode = static () => ValueTask.CompletedTask;

    /// <summary>Gets the program folder.</summary>
    internal ProgramFolder Folder { get => field ??= new(ProgramRestart.Program, TimeProvider.System); init; }

    /// <summary>Gets a value indicating whether only the isolated development desktop should start.</summary>
    internal bool IsPreview { get; init; }

    /// <summary>Gets how the program goes on after its last update.</summary>
    internal ProgramStart Began { get; init; }

    /// <summary>Gets what other starts of the program call, or <see langword="null"/>.</summary>
    internal SingleInstance? Instance { get; init; }

    /// <summary>Gets the opt-in editor configuration consumed before any child processes start.</summary>
    internal EditorBridgeSettings? EditorSettings { get; init; }

    /// <summary>Gets how the next version shows its window, or <see langword="null"/> when none follows this one.</summary>
    internal string? Next { get; private set; }

    /// <inheritdoc/>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose() => _ending.Dispose();

    /// <inheritdoc/>
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        if (!IsPreview)
        {
            Plugins.PluginRuntime.Refresh();
        }
    }

    /// <inheritdoc/>
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (IsPreview)
            {
                StartPreview(desktop);
            }
            else
            {
                Start(desktop);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Connects to the node of this machine, or runs it.</summary>
    /// <param name="setup">How this program can be updated, or <see langword="null"/> when it cannot.</param>
    /// <param name="problem">Owner-facing recovery steps on failure.</param>
    /// <param name="open">Opens the local node.</param>
    /// <returns>The node, or <see langword="null"/> when it does not start.</returns>
    internal static LocalNode? OpenNode(UpdateSetup? setup, out string problem, Func<UpdateSetup?, LocalNode> open)
    {
        try
        {
            problem = string.Empty;
            return open(setup);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or System.Net.Sockets.SocketException or
            System.Security.Cryptography.CryptographicException)
        {
            // The master still works with other hosts.
            problem = SettingsViewModel.DescribeNodeFailure(exception);
            System.Diagnostics.Trace.TraceError(exception.Message);
            return null;
        }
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
    /// <param name="restart">Knows whether the user has asked for the other version.</param>
    /// <param name="presence">Knows whether the user is back, or has begun something, in the meantime.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>A task that ends when the node is there, or does not come back.</returns>
    private static async Task WaitForNodeAsync(ProgramRestart restart, Presence presence, CancellationToken cancellationToken)
    {
        var start = TimeProvider.System.GetTimestamp();
        using var timer = new PeriodicTimer(_interval);
        while (!restart.CanStop(presence) || (!NodeHost.IsRunning(AgentGridPaths.Node) && TimeProvider.System.GetElapsedTime(start) < _patience))
        {
            _ = await timer.WaitForNextTickAsync(cancellationToken);
        }
    }

    /// <summary>Stops everything that runs in the background and closes the program.</summary>
    /// <param name="desktop">The desktop.</param>
    /// <param name="window">The window.</param>
    /// <param name="main">The master.</param>
    /// <param name="restarts">Whether the program starts again.</param>
    /// <returns>A task that ends when the program may close.</returns>
    private async Task StopAsync(IClassicDesktopStyleApplicationLifetime desktop, Window window, MainViewModel main, bool restarts)
    {
        if (_ending.IsCancellationRequested)
        {
            return;
        }

        var mode = window switch
        {
            { IsVisible: false } => ProgramRestart.Background,
            { WindowState: WindowState.Minimized } => ProgramRestart.Minimized,
            _ => string.Empty,
        };
        await _ending.CancelAsync();
        await _proof.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        window.Hide();
        await ReplyView.CloseAllAsync();
        await main.DisposeAsync();
        await _stopNode();

        // The main program starts the next version once the desktop has let this one go.
        Next = restarts ? mode : null;
        _ = Interlocked.Exchange(ref _stopped, 1);
        desktop.Shutdown();
    }

    /// <summary>Stops the node before the system ends the process. A Mac that is being turned off does that right after the program has said yes.</summary>
    private void Finish()
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            return;
        }

        var frame = new DispatcherFrame(exitWhenRequested: false);
        _ = EndAsync();
        Dispatcher.PushFrame(frame);

        async Task EndAsync()
        {
            _ = await Task.WhenAny(Task.Run(FinishAsync), Task.Delay(_finishTime));
            frame.Continue = false;
        }
    }

    /// <summary>Stops the node. The version that waits is installed then as well.</summary>
    /// <returns>A task that ends when the process may end.</returns>
    private async Task FinishAsync()
    {
        try
        {
            if (Began == ProgramStart.Trial)
            {
                await Folder.ForgiveAsync().ConfigureAwait(false);
            }

            await _stopNode().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceError(exception.Message);
        }
    }

    /// <summary>Starts the program again when another version has taken its place.</summary>
    /// <param name="stop">Closes the program so that it starts again.</param>
    /// <param name="main">The master.</param>
    /// <param name="local">This machine's node.</param>
    /// <param name="presence">Knows whether the user has begun something.</param>
    /// <param name="restart">Knows when that is.</param>
    /// <returns>A task that ends with the program.</returns>
    private async Task WatchAsync(Func<Task> stop, MainViewModel main, LocalNode? local, Presence presence, ProgramRestart restart)
    {
        try
        {
            await restart.WatchAsync(local?.Replaced ?? Task.Delay(Timeout.Infinite), local is { IsEmbedded: true }, main.OwnUpdate.Refresh, _ending.Token);
            if (local is { IsEmbedded: false })
            {
                await WaitForNodeAsync(restart, presence, _ending.Token);
            }

            await stop();
        }
        catch (OperationCanceledException) when (_ending.IsCancellationRequested)
        {
            // The user has closed the program.
        }
    }

    /// <summary>Hides the window when the user closes it, or closes the program then.</summary>
    /// <param name="window">The window.</param>
    /// <param name="main">The master.</param>
    /// <param name="quit">Closes the program.</param>
    private void FollowWindow(MainWindow window, MainViewModel main, Action quit)
    {
        window.Closing += (_, args) =>
        {
            if (args.CloseReason != WindowCloseReason.WindowClosing || _ending.IsCancellationRequested)
            {
                return;
            }

            // The program needs its window until everything has stopped.
            args.Cancel = true;
            if (!main.StaysOpen)
            {
                main.QuitWorkspace(quit);
                return;
            }

            window.Hide();
            main.ShowTrayNotice();
        };
        Tray.Show(this, () => Tray.Reveal(window), () => main.QuitWorkspace(quit));
        _ = Instance?.ListenAsync(() => Dispatcher.UIThread.Post(static state => Tray.Reveal((Window)state!), window));
    }

    /// <summary>Shows the frontend alone. No node, update watcher, editor or scheduled work starts here.</summary>
    /// <param name="desktop">The isolated desktop lifetime.</param>
    private void StartPreview(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var store = new MasterStore(AgentGridPaths.Master);
        var settings = new MasterSettings { UpdatesHosts = false, FindsUpdates = false, StaysOpen = false };
        var themes = new ThemeService(this, settings.Theme);
        var main = new MainViewModel(store, settings, themes, null, AvaloniaScheduler.Instance);
        var window = new MainWindow
        {
            DataContext = main,
            Presence = new(TimeProvider.System),
            Title = $"{MainViewModel.Title}  •  Development preview  •  Temporary profile  •  Close to return to the installed client",
        };
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        window.Closing += (_, args) =>
        {
            if (!_ending.IsCancellationRequested)
            {
                args.Cancel = true;
                _ = StopAsync(desktop, window, main, restarts: false);
            }
        };
        desktop.Exit += (_, _) => themes.Dispose();
        window.Show();
    }

    /// <summary>Creates the parts of the program and shows the window.</summary>
    /// <param name="desktop">The desktop.</param>
    private void Start(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var store = new MasterStore(AgentGridPaths.Master);
        var settings = store.Load();
        var themes = new ThemeService(this, settings.Theme);
        var presence = new Presence(TimeProvider.System);
        var restart = new ProgramRestart(() => Folder.IsReplaced, () => presence.IsAway);
        var local = OpenNode(UpdateSetup.Create(Folder, isService: false, () => presence.IsAway), out var problem, LocalNode.Open);
        _stopNode = local is null ? _stopNode : local.DisposeAsync;
        var library = Task.Run(() => UpdateLibrary.Load(Folder.Location, store.UpdatesPath));
        var main = new MainViewModel(store, settings, themes, local, AvaloniaScheduler.Instance, library, restart);
        main.Settings.NodeProblem = problem;
        main.StartEditorBridge(EditorSettings);
        presence.HasDraft = () => main.Composer.HasDraft || main.IsSending || main.IsPairing;
        var window = new MainWindow { DataContext = main, Presence = presence };
        var mode = ProgramRestart.ReadMode(desktop.Args ?? []);
        window.WindowState = mode == ProgramRestart.Minimized ? WindowState.Minimized : window.WindowState;
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (OperatingSystem.IsWindows())
        {
            ShutdownHold.Attach(window, () => main.HoldsShutdown);
        }

        void Quit() => _ = StopAsync(desktop, window, main, restarts: false);
        desktop.ShutdownRequested += (_, args) =>
        {
            // The program closes itself in another way, so the user signs out or turns the computer off. On a Mac this may also be the menu.
            if (Volatile.Read(ref _stopped) != 0 || (!_ending.IsCancellationRequested && !main.HoldsShutdown))
            {
                // The system would stop turning off when a program says no. AgentGrid stops its node after its window has closed.
                return;
            }

            // The node must stop before the process ends, so that tasks are saved.
            args.Cancel = true;
            Quit();
        };
        desktop.Exit += (_, _) => Finish();
        FollowWindow(window, main, Quit);
        if (mode != ProgramRestart.Background)
        {
            window.Show();
        }

        main.Attention.Notifier = new DesktopNotifier(window, new(store.Folder));
        main.Spelling.Use(SystemSpelling.Find, SystemSpelling.Explain);
        _ = main.Schedule.WatchAsync(_ending.Token);
        main.Release.Source = ReleaseSource.Create(store.ReleasePath);
        _ = main.Release.WatchAsync(TimeProvider.System);
        _ = WatchAsync(() => StopAsync(desktop, window, main, restarts: true), main, local, presence, restart);
        if (Began == ProgramStart.Trial)
        {
            _proof = ProveAsync(Folder, restart, _ending.Token);
        }
    }
}
