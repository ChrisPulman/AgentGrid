// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using AgentGrid.Engine.Browser;
using AgentGrid.Tests.Fakes;

namespace AgentGrid.Tests;

/// <summary>Exercises the actual Chromium boundaries and the trusted outer broker.</summary>
[NotInParallel]
internal sealed class ReplyBrowserTests
{
    /// <summary>Scripted app exercising access restrictions before requesting host review.</summary>
    private const string App = """
        <body style="background:#227755">
        <button>Interactive example</button>
        <script>
        const send = (data) => parent.postMessage({jsonrpc:"2.0", ...data},"*");
        const call = (id,args) => send({id,method:"tools/call",params:{name:"chart",arguments:args}});
        addEventListener("message", async ({data})=>{
          if(data.id === 1 && data.result) send({method:"ui/notifications/initialized"});
          if(data.method === "ui/notifications/tool-result"){
            let opaque=false;
            try { void parent.document.body; } catch { opaque=true; }
            const blocked = async url=> {try { await fetch(url,{mode:'no-cors'}); return false; } catch { return true; }};
            const network=await blocked("PROBE");
            const file=await blocked("file:///agentgrid-nonexistent.txt");
            call(2,{opaque,network,file,clipboard:!navigator.clipboard && !document.execCommand,rtc:!window.RTCPeerConnection,marker:data.params.marker});
          }
          if(data.id===2 && data.error) call(3,{denied:true});
        });
        send({id:1,method:"ui/initialize",params:{protocolVersion:"2026-01-26",appInfo:{name:"Example",version:"1.0.0"},appCapabilities:{}}});
        </script></body>
        """;

    /// <summary>Checks opaque origin, restricted APIs, request correlation and local network isolation.</summary>
    /// <returns>The native renderer assertions.</returns>
    [Test]
    internal async Task RunsOfflineAndMediatesToolRequests()
    {
        var executable = Environment.GetEnvironmentVariable("AGENTGRID_PREVIEW_BROWSER");
        if (string.IsNullOrEmpty(executable))
        {
            Skip.Test("Set AGENTGRID_PREVIEW_BROWSER to run the isolated interactive reply test.");
            return;
        }

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var folder = new TestFolder();
        using var timeout = new CancellationTokenSource(Wait.Patience);
        var token = timeout.Token;
        var id = Guid.NewGuid().ToString("N");
        var profile = Directory.CreateDirectory(Path.Combine(folder.Path, id));
        await File.WriteAllTextAsync(Path.Combine(profile.FullName, ".agentgrid-profile"), id, token);
        await using var session = new BrowserSession { Offline = true };
        await session.StartAsync(executable, profile.FullName, token);
        var html = App.Replace("PROBE", $"http://{listener.LocalEndpoint}/probe", StringComparison.Ordinal);
        var tab = await session.OpenReplyAsync(html, """{"marker":"verified"}""", true, token);
        var frame = await session.CaptureAsync(tab, token);
        await Assert.That(frame).IsNotEmpty();
        var request = await NextAsync(session, tab, token);
        using var document = JsonDocument.Parse(request);
        var args = document.RootElement.GetProperty("params").GetProperty("arguments");
        await Assert.That(args.GetProperty("opaque").GetBoolean()).IsTrue();
        await Assert.That(args.GetProperty("rtc").GetBoolean()).IsTrue();
        await Assert.That(args.GetProperty("clipboard").GetBoolean()).IsTrue();
        await Assert.That(args.GetProperty("network").GetBoolean()).IsTrue();
        await Assert.That(args.GetProperty("file").GetBoolean()).IsTrue();
        await Assert.That(args.GetProperty("marker").GetString()).IsEqualTo("verified");
        await Assert.That(listener.Pending()).IsFalse();
        await Assert.That(await session.PendingReplyAsync(tab, token)).IsEmpty();
        await session.AnswerReplyAsync(tab, """{"jsonrpc":"2.0","id":2,"error":{"code":-32001,"message":"Denied"}}""", token);
        await Assert.That(await NextAsync(session, tab, token)).Contains("\"denied\":true");
    }

    /// <summary>Waits for the child to finish its handshake and send a proposal.</summary>
    /// <param name="session">The disposable browser.</param>
    /// <param name="tab">The reply page.</param>
    /// <param name="token">Test lifetime.</param>
    /// <returns>The first request.</returns>
    private static async Task<string> NextAsync(BrowserSession session, BrowserTab tab, CancellationToken token)
    {
        const int intervalMilliseconds = 100;
        const int attempts = 60;
        for (var index = 0; index < attempts; index++)
        {
            var request = await session.PendingReplyAsync(tab, token);
            if (request.Length > 0)
            {
                return request;
            }

            await Task.Delay(intervalMilliseconds, token);
        }

        return string.Empty;
    }
}
