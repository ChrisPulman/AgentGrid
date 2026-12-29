// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;

namespace AgentGrid.App.ViewModels;

/// <summary>Owns an explicitly opened disposable browser for local test pages.</summary>
internal sealed partial class DesktopViewModel
{
    /// <summary>The disposable browser owned by this review dialog.</summary>
    private PreviewBrowser? _ownedBrowser;

    /// <summary>Gets or sets the local page entered by the owner.</summary>
    public string LocalAddress
    {
        get;
        set
        {
            if (Busy || Active || value == field)
            {
                return;
            }

            _ = Set(ref field, value);
            BrowserConsent = false;
            ResetSource();
            BrowserPort = string.Empty;
        }
    } = string.Empty;

    /// <summary>Gets or sets explicit permission to open and inspect a local test page.</summary>
    public bool BrowserConsent { get; set => Set(ref field, value); }

    /// <summary>Detects only known installation locations; no executable comes from a prompt or page.</summary>
    /// <returns>An installed browser path, or null.</returns>
    internal static string? InstalledBrowser()
    {
        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe"),
            "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
            "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge",
            "/usr/bin/google-chrome", "/usr/bin/chromium", "/usr/bin/chromium-browser",
        ];
        foreach (var candidate in candidates)
        {
            if (Path.IsPathFullyQualified(candidate) && File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Opens a local test page in an installed Chromium browser with fresh disposable state.</summary>
    /// <returns>The opening and target refresh.</returns>
    internal async Task OpenLocalBrowserAsync()
    {
        if (Busy || Active || !BrowserMode || _closing.IsCancellationRequested)
        {
            return;
        }

        if (!BrowserConsent)
        {
            Status = "Approve opening and inspecting your local test page first.";
            return;
        }

        PreviewBrowser? browser = null;
        try
        {
            _ = PreviewSelection.LocalUrl(LocalAddress);
            var executable = InstalledBrowser();
            if (executable is null)
            {
                Status = "Install Chrome, Edge or Chromium, or use the advanced local debugging port.";
                return;
            }

            ResetSource();
            Busy = true;
            Status = "Opening your local test page in a disposable profile…";
            browser = new();
            await browser.OpenAsync(executable, LocalAddress, consent: true);
            if (_closing.IsCancellationRequested)
            {
                return;
            }

            Busy = false;
            BrowserPort = browser.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _ownedBrowser = browser;
            browser = null;
            await RefreshAsync();
        }
        catch (Exception error) when (BrowserOpenFailure(error))
        {
            Status = "Could not open this local test page. Check the local server and installed browser, then try again.";
        }
        finally
        {
            browser?.Dispose();
            Busy = false;
        }
    }

    /// <summary>Recognizes recoverable browser startup and loopback connection failures.</summary>
    /// <param name="error">The startup failure.</param>
    /// <returns>Whether the owner can retry opening the page.</returns>
    private static bool BrowserOpenFailure(Exception error) => Handled(error)
        || error is System.Net.Http.HttpRequestException or System.ComponentModel.Win32Exception or System.Net.WebSockets.WebSocketException;

    /// <summary>Closes only the browser profile opened by this dialog.</summary>
    private void CloseOwnedBrowser()
    {
        _ownedBrowser?.Dispose();
        _ownedBrowser = null;
    }
}
