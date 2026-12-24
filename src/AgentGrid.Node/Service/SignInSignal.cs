// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace AgentGrid.Node.Service;

/// <summary>Tells a node that runs without its user that the user has signed in.</summary>
[SupportedOSPlatform("windows")]
internal static class SignInSignal
{
    /// <summary>The name both sides use.</summary>
    private const string Name = @"Global\AgentGridNodeSignedIn";

    /// <summary>Creates the signal. The user can read it but not change it.</summary>
    /// <param name="userSid">The user.</param>
    /// <returns>The signal.</returns>
    internal static EventWaitHandle Create(string userSid)
    {
        var security = new EventWaitHandleSecurity();
        security.AddAccessRule(new(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), EventWaitHandleRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new(new SecurityIdentifier(userSid), EventWaitHandleRights.Synchronize, AccessControlType.Allow));
        return EventWaitHandleAcl.Create(initialState: false, EventResetMode.ManualReset, Name, out _, security);
    }

    /// <summary>Checks whether the user has signed in.</summary>
    /// <returns>Whether the service has said so.</returns>
    internal static bool IsSet()
    {
        if (!EventWaitHandleAcl.TryOpenExisting(Name, EventWaitHandleRights.Synchronize, out var signal))
        {
            return false;
        }

        using (signal)
        {
            return signal.WaitOne(0);
        }
    }
}
