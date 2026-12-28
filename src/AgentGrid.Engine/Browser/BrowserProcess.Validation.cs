// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Engine.Browser;

/// <summary>Validates the executable and application profile before launch.</summary>
internal sealed partial class BrowserProcess
{
    /// <summary>Rejects shell commands and executables outside supported browser families.</summary>
    /// <param name="executable">The configured executable.</param>
    /// <exception cref="ArgumentException">The executable is not an absolute supported browser path.</exception>
    /// <exception cref="FileNotFoundException">The executable is absent.</exception>
    private static void ValidateExecutable(string executable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        string[] names = ["chrome", "google-chrome", "google-chrome-stable", "chromium", "chromium-browser", "microsoft-edge", "microsoft-edge-stable", "msedge"];
        if (OperatingSystem.IsWindows())
        {
            names = ["chrome.exe", "msedge.exe", "chromium.exe"];
        }
        else if (OperatingSystem.IsMacOS())
        {
            names = ["Google Chrome", "Microsoft Edge", "Chromium"];
        }

        if (!Path.IsPathFullyQualified(executable) || !names.Contains(Path.GetFileName(executable), OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal))
        {
            throw new ArgumentException("An absolute Chrome, Edge, or Chromium executable is required.", nameof(executable));
        }

        if (!File.Exists(executable))
        {
            throw new FileNotFoundException("The configured Chromium executable does not exist.", executable);
        }
    }

    /// <summary>Refuses personal profiles and filesystem aliases before launching a child.</summary>
    /// <param name="folder">The dedicated application profile directory.</param>
    /// <exception cref="ArgumentException">The profile path is not absolute.</exception>
    /// <exception cref="IOException">The profile is unowned or traverses a filesystem link.</exception>
    private static void ValidateFolder(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        if (!Path.IsPathFullyQualified(folder))
        {
            throw new ArgumentException("An absolute application profile directory is required.", nameof(folder));
        }

        var directory = new DirectoryInfo(folder);
        ValidateAncestors(directory);

        var marker = Path.Combine(folder, ".agentgrid-profile");
        if (!Guid.TryParseExact(directory.Name, "N", out _) || !File.Exists(marker)
            || (File.GetAttributes(marker) & FileAttributes.ReparsePoint) != 0
            || new FileInfo(marker).Length != 32 || File.ReadAllText(marker) != directory.Name)
        {
            throw new IOException("Only an application-owned browser profile may be opened.");
        }

        foreach (var name in new[] { ".agentgrid-browser.lock", "DevToolsActivePort" })
        {
            var path = Path.Combine(folder, name);
            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("Browser control files cannot be filesystem links.");
            }
        }
    }

    /// <summary>Rejects linked profile ancestors.</summary>
    /// <param name="directory">The profile directory.</param>
    /// <exception cref="IOException">An ancestor is linked.</exception>
    private static void ValidateAncestors(DirectoryInfo directory)
    {
        for (var ancestor = directory; ancestor is not null; ancestor = ancestor.Parent)
        {
            if ((ancestor.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("Browser profiles cannot traverse filesystem links.");
            }
        }
    }
}
