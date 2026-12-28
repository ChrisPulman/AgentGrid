// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Browser;

/// <summary>Discovers officially installed platform browsers.</summary>
internal sealed partial class BrowserProcess
{
    /// <summary>Finds a platform browser without consulting shell search paths.</summary>
    /// <returns>An absolute executable path or an empty string.</returns>
    internal static string Discover()
    {
        string[] paths =
        [
            "/usr/bin/google-chrome", "/usr/bin/google-chrome-stable", "/usr/bin/chromium", "/usr/bin/chromium-browser",
            "/usr/bin/microsoft-edge", "/opt/google/chrome/chrome", "/opt/microsoft/msedge/msedge",
        ];
        if (OperatingSystem.IsWindows())
        {
            const string Application = "Application";
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            paths =
            [
                Path.Combine(programFiles, "Google", "Chrome", Application, "chrome.exe"),
                Path.Combine(programFilesX86, "Microsoft", "Edge", Application, "msedge.exe"),
                Path.Combine(programFiles, "Microsoft", "Edge", Application, "msedge.exe"),
                Path.Combine(local, "Google", "Chrome", Application, "chrome.exe"),
            ];
        }
        else if (OperatingSystem.IsMacOS())
        {
            paths =
            [
                "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
                "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge",
                "/Applications/Chromium.app/Contents/MacOS/Chromium",
            ];
        }

        foreach (var path in paths)
        {
            if (File.Exists(path))
            {
                return path;
            }
        }

        return string.Empty;
    }
}
