// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Diagnostics;
using AgentGrid.App.ViewModels;

namespace AgentGrid.Tests;

/// <summary>Tests safe local device-manager launch planning without opening desktop applications.</summary>
internal sealed class DeviceManagerLauncherTests
{
    /// <summary>Environment variable selecting the Android Studio installation.</summary>
    private const string StudioHome = "ANDROID_STUDIO_HOME";

    /// <summary>Apple configuration is explicitly limited to a Mac.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task IosRequiresMacWithoutProbingOrLaunching()
    {
        var result = DeviceManagerLauncher.Open(
            true,
            false,
            true,
            static _ => throw new InvalidOperationException(),
            static _ => throw new InvalidOperationException(),
            static _ => throw new InvalidOperationException());
        await Assert.That(result).Contains("macOS Master");
    }

    /// <summary>An Android Studio installation containing spaces is an executable, never command text.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AndroidUsesAbsoluteConfiguredExecutable()
    {
        var root = Path.Combine(Path.GetTempPath(), "Android Studio & tools");
        var executable = Path.Combine(root, "bin", "studio64.exe");
        ProcessStartInfo? captured = null;
        var result = DeviceManagerLauncher.Open(false, false, true, name => name == StudioHome ? root : null, path => path == executable, start => (captured = start) == start);
        await Assert.That(captured?.FileName).IsEqualTo(executable);
        await Assert.That(captured!.UseShellExecute).IsFalse();
        await Assert.That(captured?.ArgumentList.Count).IsEqualTo(0);
        await Assert.That(result).Contains("Device Manager");
        await Assert.That(result).Contains("refresh devices");
    }

    /// <summary>Visual Studio hosts can use their installed Android manager directly.</summary>
    /// <returns>The launcher checks.</returns>
    [Test]
    internal async Task VisualStudioManager()
    {
        const string executable = "AndroidDevices.exe";
        var root = Path.GetTempPath();
        ProcessStartInfo? captured = null;
        var result = DeviceManagerLauncher.Open(
            false,
            false,
            true,
            name => name == "ProgramFiles" ? root : null,
            static path => Path.GetFileName(path) == executable,
            start => (captured = start) == start);
        await Assert.That(Path.GetFileName(captured?.FileName)).IsEqualTo(executable);
        await Assert.That(captured!.UseShellExecute).IsTrue();
        await Assert.That(captured.Verb).IsEmpty();
        await Assert.That(result).Contains("Android Device Manager");
    }

    /// <summary>A selected Xcode developer directory resolves the Simulator bundle as one argument.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SimulatorUsesDeveloperDirectoryAndArgumentList()
    {
        var root = Path.Combine(Path.GetTempPath(), "Custom Xcode", "Contents", "Developer");
        var bundle = Path.Combine(root, "Applications", "Simulator.app");
        ProcessStartInfo? captured = null;
        var result = DeviceManagerLauncher.Open(true, true, false, name => name == "DEVELOPER_DIR" ? root : null, path => path == bundle, start => (captured = start) == start);
        await Assert.That(captured?.FileName).IsEqualTo("/usr/bin/open");
        await Assert.That(captured!.UseShellExecute).IsFalse();
        await Assert.That(captured?.ArgumentList[0]).IsEqualTo("-a");
        await Assert.That(captured?.ArgumentList[1]).IsEqualTo(bundle);
        await Assert.That(result).Contains("Requested Simulator");
    }

    /// <summary>Relative configuration never causes a local executable to run.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task MissingOrRelativeInstallationsGiveManualInstructions()
    {
        var result = DeviceManagerLauncher.Open(
            false,
            false,
            true,
            static name => name == StudioHome ? "relative" : null,
            static path => path.Contains("relative", StringComparison.Ordinal),
            static _ => throw new InvalidOperationException("Unexpected launch"));
        await Assert.That(result).Contains("not found");
        await Assert.That(result).Contains("open it manually");
    }

    /// <summary>OS launch failures become actionable text.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task StartFailureReturnsInstructions()
    {
        var root = Path.GetTempPath();
        var result = DeviceManagerLauncher.Open(false, false, true, name => name == StudioHome ? root : null, static _ => true, static _ => throw new Win32Exception("launch denied"));
        await Assert.That(result).Contains("launch denied");
        await Assert.That(result).Contains("Open it manually");
    }

    /// <summary>Declining an operating system prompt is a normal outcome.</summary>
    /// <returns>The launch result.</returns>
    [Test]
    internal async Task CancelledManagerLaunch()
    {
        const int cancelled = 1223;
        var result = DeviceManagerLauncher.Open(
            false,
            false,
            true,
            static name => name == "ProgramFiles" ? Path.GetTempPath() : null,
            static path => Path.GetFileName(path) == "AndroidDevices.exe",
            static _ => throw new Win32Exception(cancelled));
        await Assert.That(result).Contains("cancelled");
    }

    /// <summary>A null process result does not claim the tool opened successfully.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UnstartedProcessReturnsFailure()
    {
        var result = DeviceManagerLauncher.Open(false, false, true, static name => name == StudioHome ? Path.GetTempPath() : null, static _ => true, static _ => false);
        await Assert.That(result).Contains("could not be started");
    }
}
