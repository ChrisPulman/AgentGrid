// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Diagnostics;

namespace AgentGrid.Engine.Browser;

/// <summary>Applies process-wide restrictions to throwaway reply renderers.</summary>
internal sealed partial class BrowserProcess
{
    /// <summary>Prevents direct resolution, proxy bypass and network-dependent browser features.</summary>
    /// <param name="start">The isolated process configuration.</param>
    private static void AddOfflineFlags(ProcessStartInfo start)
    {
        string[] flags =
        [
            "--proxy-server=http://127.0.0.1:0", "--proxy-bypass-list=<-loopback>", "--host-resolver-rules=MAP * ~NOTFOUND",
            "--disable-quic", "--disable-background-networking", "--disable-domain-reliability", "--disable-notifications",
            "--disable-speech-api", "--disable-print-preview", "--disable-gpu", "--mute-audio", "--disable-breakpad",
            "--force-webrtc-ip-handling-policy=disable_non_proxied_udp", "--js-flags=--max-old-space-size=96", "--renderer-process-limit=2",
        ];
        foreach (var flag in flags)
        {
            start.ArgumentList.Insert(0, flag);
        }
    }
}
