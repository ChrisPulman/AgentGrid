// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services.Mobile.Push;

namespace AgentGrid.App.Services.Mobile;

/// <summary>Stores owner-selected provider paths separately from credential contents.</summary>
internal sealed partial class MobileHost
{
    /// <summary>Gets the local Firebase override, or an empty value when startup configuration applies.</summary>
    internal string FirebaseServiceAccountPath => _profile.FirebaseServiceAccountPath;

    /// <summary>Validates and saves a local Firebase override, or restores startup configuration.</summary>
    /// <param name="path">Absolute local service-account path, or empty to clear the override.</param>
    /// <returns>The configuration update, effective for subsequent deliveries.</returns>
    internal async Task ConfigureFirebaseAsync(string path)
    {
        if (path.Length > 0)
        {
            MobilePushAuthorization.ValidateGoogleCredential(path);
        }

        await _pushGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var settings = path.Length > 0 ? _pushDefaults with { GoogleKeyPath = path } : _pushDefaults;
            var replacement = new MobilePushSender(settings);
            try
            {
                lock (_gate)
                {
                    AgentGrid.Core.Security.PrivateFile.CreateFolder(_folder);
                    Save(_profile with { FirebaseServiceAccountPath = path });
                }
            }
            catch
            {
                replacement.Dispose();
                throw;
            }

            var previous = _push;
            _push = replacement;
            previous.Dispose();
            AlertStatus = "Push configuration updated. File validation does not confirm notification delivery.";
        }
        finally
        {
            _ = _pushGate.Release();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Finishes a delivery before the selected provider configuration can be replaced.</summary>
    /// <param name="registration">The opted-in destination.</param>
    /// <param name="taskId">The task identity.</param>
    /// <param name="token">The listener lifetime.</param>
    /// <returns>Whether the provider accepted the alert.</returns>
    private async Task<bool> SendAlertAsync(MobileRegistration registration, Guid taskId, CancellationToken token)
    {
        await _pushGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await _push.SendAsync(registration.Platform, registration.Destination, registration.Device.Id, taskId, token).ConfigureAwait(false);
        }
        finally
        {
            _ = _pushGate.Release();
        }
    }
}
