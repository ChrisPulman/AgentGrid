// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using AgentGrid.Core.Updates;
using AgentGrid.Engine.Updates;
using Microsoft.Win32;

namespace AgentGrid.Node.Service;

/// <summary>Installs new versions with the rights of the Windows service. The node has checked and tried them, but its user can change the files, so everything is checked again.</summary>
/// <param name="userSid">The user of the node.</param>
[SupportedOSPlatform("windows")]
internal sealed class ServiceUpdate(string userSid)
{
    /// <summary>How often the node of a new version may stop.</summary>
    private const int MaxStops = 3;

    /// <summary>How long the node of a new version has to run before the old one is given up.</summary>
    private static readonly TimeSpan _trialTime = TimeSpan.FromSeconds(60);

    /// <summary>The programs of the service.</summary>
    private readonly ProgramFolder _program = new(Restart.Location, TimeProvider.System);

    /// <summary>How often the node of a new version has stopped.</summary>
    private int _stops;

    /// <summary>Finds the folder in which the node of a user leaves a new version.</summary>
    /// <param name="userSid">The user.</param>
    /// <returns>The folder.</returns>
    /// <exception cref="InvalidOperationException">The user has no profile on this computer.</exception>
    internal static string FindStage(string userSid)
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\{userSid}");
        return key?.GetValue("ProfileImagePath") is string profile
            ? UpdateSetup.GetSharedPath(Path.Combine(profile, "AppData", "Local"))
            : throw new InvalidOperationException("The user of the node has no profile on this computer.");
    }

    /// <summary>Finishes or takes back an update that was interrupted.</summary>
    /// <returns>Whether the service has to start again.</returns>
    internal async Task<bool> BeginAsync() => await _program.BeginAsync().ConfigureAwait(false) == ProgramStart.Restart;

    /// <summary>Keeps a new version once its node has worked for a while.</summary>
    /// <param name="elapsed">How long the node has been running.</param>
    /// <returns>A task that ends when that is recorded.</returns>
    internal async Task ConfirmAsync(TimeSpan elapsed)
    {
        if (elapsed <= _trialTime)
        {
            return;
        }

        await _program.ConfirmAsync().ConfigureAwait(false);
    }

    /// <summary>Does not count this start, because the service was told to stop.</summary>
    /// <returns>A task that ends when that is recorded.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ForgiveAsync() => _program.ForgiveAsync();

    /// <summary>Handles the end of the node.</summary>
    /// <param name="node">The node.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>Whether another version is in place, so that the service has to start again.</returns>
    internal async Task<bool> HandleEndAsync(UserProcess node, CancellationToken cancellationToken)
    {
        if (node.ExitCode == Restart.ExitCode)
        {
            return _program.IsReplaced || await InstallAsync(node, cancellationToken).ConfigureAwait(false);
        }

        if (node.ExitCode == 0 || !_program.IsOnTrial)
        {
            return false;
        }

        _stops++;
        return _stops >= MaxStops && await _program.ReturnAsync("The node of the new version stopped again and again.").ConfigureAwait(false);
    }

    /// <summary>Installs the version that the node has left.</summary>
    /// <param name="node">The node.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>Whether the version is in place. When it is not, the node learns why at its next start.</returns>
    private async Task<bool> InstallAsync(UserProcess node, CancellationToken cancellationToken)
    {
        var version = string.Empty;
        try
        {
            var stage = FindStage(userSid);
            var package = await UpdateStage.ReadAsync(UpdateTrust.BuiltIn, Open, cancellationToken).ConfigureAwait(false);
            version = package.Version;
            await UpdateStage.InstallAsync(_program, package, Open, cancellationToken).ConfigureAwait(false);
            return true;

            Stream Open(string name) => node.OpenFile(Path.Combine(stage, name));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException
            or Win32Exception or CryptographicException or ArgumentException)
        {
            ServiceLog.Warn($"Version {version} could not be installed: {exception.Message}");
            _program.SaveFailure(version, $"The service could not install the version: {exception.Message}");
            return false;
        }
    }
}
