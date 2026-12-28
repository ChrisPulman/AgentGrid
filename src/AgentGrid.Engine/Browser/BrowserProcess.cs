// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;

namespace AgentGrid.Engine.Browser;

/// <summary>Owns one isolated headless Chromium child and its exclusive profile lease.</summary>
internal sealed partial class BrowserProcess : IAsyncDisposable
{
    /// <summary>The launched child, never an attached personal browser.</summary>
    private Process? _process;

    /// <summary>The lease held until the owned child exits.</summary>
    private FileStream? _lease;

    /// <summary>Prevents reuse after disposal.</summary>
    private int _disposed;

    /// <summary>Allows graceful protocol closure, then terminates only the owned child tree.</summary>
    /// <returns>The cleanup operation.</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            if (_process is not null)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(ShutdownSeconds));
                try
                {
                    await _process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    if (!_process.HasExited)
                    {
                        _process.Kill(entireProcessTree: true);
                        await _process.WaitForExitAsync().ConfigureAwait(false);
                    }
                }
            }
        }
        finally
        {
            _process?.Dispose();
            _lease?.Dispose();
            _process = null;
            _lease = null;
        }
    }

    /// <summary>Validates a browser-level endpoint published by the owned process.</summary>
    /// <param name="content">The two-line DevToolsActivePort file.</param>
    /// <returns>The validated endpoint, or null while incomplete or invalid.</returns>
    internal static Uri? ParseEndpoint(string content)
    {
        var lines = content.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return lines.Length != 2 || !int.TryParse(lines[0], NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1 or > MaximumPort
            || !lines[1].StartsWith("/devtools/browser/", StringComparison.Ordinal)
            || !Guid.TryParseExact(lines[1]["/devtools/browser/".Length..], "D", out _)
            ? null
            : new($"ws://127.0.0.1:{port}{lines[1]}", UriKind.Absolute);
    }

    /// <summary>Starts a browser against a marked application profile.</summary>
    /// <param name="executable">An absolute supported Chromium executable.</param>
    /// <param name="folder">An application-owned profile directory.</param>
    /// <param name="token">Cancels startup.</param>
    /// <returns>The fresh browser-level loopback debugging endpoint.</returns>
    /// <exception cref="InvalidOperationException">The launcher is already running or the browser fails to start.</exception>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal Task<Uri> StartAsync(string executable, string folder, CancellationToken token) => StartAsync(executable, folder, false, token);

    /// <summary>Starts a dedicated browser with the selected network policy.</summary>
    /// <param name="executable">The browser binary.</param>
    /// <param name="folder">The owned profile.</param>
    /// <param name="offline">Whether to disable outbound traffic for reply rendering.</param>
    /// <param name="token">Startup cancellation.</param>
    /// <returns>The debugging socket.</returns>
    /// <exception cref="InvalidOperationException">The browser is already in use.</exception>
    internal async Task<Uri> StartAsync(string executable, string folder, bool offline, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (_process is not null || _lease is not null)
        {
            throw new InvalidOperationException("This browser has already been started.");
        }

        ValidateExecutable(executable);
        ValidateFolder(folder);
        token.ThrowIfCancellationRequested();
        _lease = new(Path.Combine(folder, ".agentgrid-browser.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        try
        {
            ValidateFolder(folder);
            var portFile = Path.Combine(folder, "DevToolsActivePort");
            if (File.Exists(portFile))
            {
                File.Delete(portFile);
            }

            var start = CreateStart(executable, folder);
            if (offline)
            {
                AddOfflineFlags(start);
            }

            _process = Process.Start(start) ?? throw new InvalidOperationException("Chromium could not be started.");
            return await WaitEndpointAsync(portFile, token).ConfigureAwait(false);
        }
        catch
        {
            await DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
