// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

namespace AgentGrid.Mobile.Client;

/// <summary>Limits push authorization to the pairing that requested it.</summary>
internal sealed partial class MobileSession
{
    /// <summary>Gets the pairing allowed to submit native token callbacks.</summary>
    internal string AlertDevice
    {
        get
        {
            lock (_sync)
            {
                return _state.AlertsEnabled ? DeviceId : string.Empty;
            }
        }
    }

    /// <summary>Records platform approval only if the requesting phone is still paired.</summary>
    /// <param name="device">Pairing at the time the user requested permission.</param>
    /// <returns>Whether registration may proceed.</returns>
    internal bool ConfirmAlerts(string device)
    {
        lock (_sync)
        {
            if (string.IsNullOrEmpty(device) || device != DeviceId)
            {
                return false;
            }

            Commit(_state with { AlertsEnabled = true });
            return true;
        }
    }
}
