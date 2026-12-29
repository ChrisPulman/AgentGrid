// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace AgentGrid.App.ViewModels;

/// <summary>Opens local development tools for configuring virtual test devices.</summary>
internal static class DeviceManagerLauncher
{
    /// <summary>The Android development tool name and installation folder.</summary>
    private const string AndroidStudio = "Android Studio";

    /// <summary>The macOS application folder name.</summary>
    private const string Applications = "Applications";

    /// <summary>The Windows Android Studio executable.</summary>
    private const string StudioExecutable = "studio64.exe";

    /// <summary>Windows ERROR_CANCELLED when the owner declines the launch.</summary>
    private const int Cancelled = 1223;

    /// <summary>The Visual Studio Android Device Manager executable.</summary>
    private const string Manager = "AndroidDevices.exe";

    /// <summary>Opens a device configuration tool on the local Master computer.</summary>
    /// <param name="ios">Whether to open the iOS Simulator instead of Android Studio.</param>
    /// <returns>Instructions or the reason the tool could not be opened.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static string Open(bool ios) => Open(
        ios,
        OperatingSystem.IsMacOS(),
        OperatingSystem.IsWindows(),
        Environment.GetEnvironmentVariable,
        static path => File.Exists(path) || Directory.Exists(path),
        static start =>
        {
            using var process = Process.Start(start);
            return process is not null;
        });

    /// <summary>Resolves and launches a tool through explicit, replaceable local dependencies.</summary>
    /// <param name="ios">Whether to configure iOS devices.</param>
    /// <param name="mac">Whether this computer runs macOS.</param>
    /// <param name="windows">Whether this computer runs Windows.</param>
    /// <param name="environment">Reads installation environment variables.</param>
    /// <param name="exists">Checks known installation locations.</param>
    /// <param name="launch">Starts a resolved executable without a command shell.</param>
    /// <returns>A user-facing result.</returns>
    internal static string Open(bool ios, bool mac, bool windows, Func<string, string?> environment, Func<string, bool> exists, Func<ProcessStartInfo, bool> launch)
    {
        if (ios && !mac)
        {
            return "iOS Simulator requires Xcode on a macOS Master. Configure and start the simulator on that Mac, then refresh devices.";
        }

        var instructions = ios
            ? "In Simulator, use File > Open Simulator to choose a device. Add simulator runtimes in Xcode Settings > Components, then refresh devices."
            : "In Android Studio, open Device Manager (or More Actions > Virtual Device Manager from the welcome screen), create and start an Android virtual device, then refresh devices.";
        var name = ios ? "Simulator" : AndroidStudio;
        try
        {
            var tool = Resolve(ios, mac, windows, environment, exists);
            if (Path.GetFileName(tool) == Manager)
            {
                name = "Android Device Manager";
                instructions = "Create or edit a virtual device, start it, then discover devices again.";
            }

            return Launch(tool, name, instructions, mac, launch);
        }
        catch (Win32Exception error) when (error.NativeErrorCode == Cancelled)
        {
            return "Device manager launch cancelled.";
        }
        catch (Exception error) when (IsLaunchError(error))
        {
            return $"Unable to open the device configuration tool: {error.Message} Open it manually. {instructions}";
        }
    }

    /// <summary>Recognizes expected local installation and process failures.</summary>
    /// <param name="error">The error to classify.</param>
    /// <returns>Whether manual launch instructions can handle the error.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsLaunchError(Exception error) =>
        error is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or NotSupportedException;

    /// <summary>Starts an installed tool without interpreting any path as shell commands.</summary>
    /// <param name="tool">The resolved installation.</param>
    /// <param name="name">The tool name.</param>
    /// <param name="instructions">Instructions for configuring devices.</param>
    /// <param name="mac">Whether to use the macOS application launcher.</param>
    /// <param name="launch">Starts the resolved process.</param>
    /// <returns>A user-facing launch result.</returns>
    private static string Launch(string? tool, string name, string instructions, bool mac, Func<ProcessStartInfo, bool> launch)
    {
        if (tool is null)
        {
            return $"{name} was not found on this Master. Install it or open it manually. {instructions}";
        }

        var start = mac ? new ProcessStartInfo("/usr/bin/open", ["-a", tool]) : new ProcessStartInfo(tool);

        // Windows handles the installed manager's own manifest and consent dialog.
        start.UseShellExecute = !mac && Path.GetFileName(tool) == Manager;
        return launch(start)
            ? $"Requested {name} on this Master. {instructions}"
            : $"The device configuration tool could not be started. Open it manually. {instructions}";
    }

    /// <summary>Resolves standard installations for the selected platform.</summary>
    /// <param name="ios">Whether to resolve the iOS Simulator.</param>
    /// <param name="mac">Whether this computer runs macOS.</param>
    /// <param name="windows">Whether this computer runs Windows.</param>
    /// <param name="environment">Reads installation roots.</param>
    /// <param name="exists">Checks installation paths.</param>
    /// <returns>An absolute installed tool location, if found.</returns>
    private static string? Resolve(bool ios, bool mac, bool windows, Func<string, string?> environment, Func<string, bool> exists)
    {
        var home = environment(windows ? "USERPROFILE" : "HOME");
        if (ios)
        {
            return Find(
                exists,
                Combine(environment("DEVELOPER_DIR"), Applications, "Simulator.app"),
                "/Applications/Xcode.app/Contents/Developer/Applications/Simulator.app",
                Combine(home, Applications, "Xcode.app", "Contents", "Developer", Applications, "Simulator.app"));
        }

        return mac
            ? Find(exists, "/Applications/Android Studio.app", Combine(home, Applications, "Android Studio.app"))
            : ResolveAndroid(windows, home, environment, exists);
    }

    /// <summary>Resolves Windows or Linux Android Studio installations.</summary>
    /// <param name="windows">Whether to use Windows installation locations.</param>
    /// <param name="home">The user home folder.</param>
    /// <param name="environment">Reads installation roots.</param>
    /// <param name="exists">Checks installation paths.</param>
    /// <returns>An installed executable, if found.</returns>
    private static string? ResolveAndroid(bool windows, string? home, Func<string, string?> environment, Func<string, bool> exists)
    {
        var root = environment("ANDROID_STUDIO_HOME");
        return windows
            ? Find(
                exists,
                Combine(root, "bin", StudioExecutable),
                Combine(environment("ProgramFiles"), "Android", AndroidStudio, "bin", StudioExecutable),
                Combine(environment("LOCALAPPDATA"), "Programs", AndroidStudio, "bin", StudioExecutable)) ?? VisualStudioManager(environment("ProgramFiles"), exists)
            : Find(
                exists,
                Combine(root, "bin", "studio.sh"),
                "/opt/android-studio/bin/studio.sh",
                Combine(home, "android-studio", "bin", "studio.sh"));
    }

    /// <summary>Checks stable Visual Studio editions before preview installations.</summary>
    /// <param name="root">System program files directory.</param>
    /// <param name="exists">File probe.</param>
    /// <returns>The Android Device Manager executable if installed.</returns>
    private static string? VisualStudioManager(string? root, Func<string, bool> exists)
    {
        string[] editions = ["Enterprise", "Professional", "Community", "Insiders", "Preview", "Canary"];
        string[] versions = ["18", "2022"];
        foreach (var version in versions)
        {
            foreach (var edition in editions)
            {
                var folder = Combine(root, "Microsoft Visual Studio", version, edition, "Common7", "IDE", "Extensions", "Microsoft", "Maui");
                if (Find(exists, Combine(folder, "AndroidDeviceManager", Manager)) is { } path)
                {
                    return path;
                }
            }
        }

        return null;
    }

    /// <summary>Finds the first installed candidate without searching the working directory or PATH.</summary>
    /// <param name="exists">Checks installation locations.</param>
    /// <param name="candidates">Known installation locations.</param>
    /// <returns>The installed location, if present.</returns>
    private static string? Find(Func<string, bool> exists, params string?[] candidates)
    {
        foreach (var path in candidates)
        {
            if (!string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path) && exists(path))
            {
                return path;
            }
        }

        return null;
    }

    /// <summary>Builds a candidate only when its installation root is configured.</summary>
    /// <param name="root">The installation root.</param>
    /// <param name="parts">Relative path components.</param>
    /// <returns>The candidate path, if configured.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string? Combine(string? root, params string[] parts) =>
        string.IsNullOrWhiteSpace(root) ? null : Path.Combine([root, .. parts]);
}
