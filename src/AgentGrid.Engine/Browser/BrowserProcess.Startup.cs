// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace AgentGrid.Engine.Browser;

/// <summary>Owns one isolated headless Chromium child and its exclusive profile lease.</summary>
internal sealed partial class BrowserProcess
{
    /// <summary>Maximum valid TCP port.</summary>
    private const int MaximumPort = 65_535;

    /// <summary>Startup deadline in seconds.</summary>
    private const int StartupSeconds = 20;

    /// <summary>Graceful shutdown deadline in seconds.</summary>
    private const int ShutdownSeconds = 10;

    /// <summary>Maximum wait for delayed Windows file closure after forced termination.</summary>
    private const int ProfileReleaseSeconds = 90;

    /// <summary>Port-file polling interval.</summary>
    private const int PollMilliseconds = 50;

    /// <summary>Builds the isolated browser command without shell interpretation.</summary>
    /// <param name="executable">The validated executable.</param>
    /// <param name="folder">The owned profile.</param>
    /// <returns>The configured child process command.</returns>
    private static ProcessStartInfo CreateStart(string executable, string folder)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true };
        string[] arguments =
        [
            "--headless=new", "--remote-debugging-address=127.0.0.1", "--remote-debugging-port=0", $"--user-data-dir={folder}",
            "--disable-extensions", "--disable-sync", "--disable-background-networking", "--disable-component-update",
            "--disable-default-apps", "--disable-save-password-bubble", "--no-first-run", "--no-default-browser-check", "about:blank",
        ];
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return start;
    }

    /// <summary>Waits for the fresh debugging endpoint of this owned child.</summary>
    /// <param name="portFile">The port publication file.</param>
    /// <param name="token">Cancels startup.</param>
    /// <returns>The validated endpoint.</returns>
    /// <exception cref="InvalidOperationException">The child exits before endpoint publication.</exception>
    private async Task<Uri> WaitEndpointAsync(string portFile, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(StartupSeconds));
        while (true)
        {
            timeout.Token.ThrowIfCancellationRequested();
            if (_process!.Process.HasExited)
            {
                throw new InvalidOperationException("Chromium exited before opening its debugging endpoint.");
            }

            try
            {
                if (File.Exists(portFile) && new FileInfo(portFile).Length <= 1024)
                {
                    var endpoint = ParseEndpoint(await File.ReadAllTextAsync(portFile, timeout.Token).ConfigureAwait(false));
                    if (endpoint is not null)
                    {
                        return endpoint;
                    }
                }
            }
            catch (IOException)
            {
                // Chromium may still be atomically publishing its endpoint.
            }

            await Task.Delay(PollMilliseconds, timeout.Token).ConfigureAwait(false);
        }
    }
}
