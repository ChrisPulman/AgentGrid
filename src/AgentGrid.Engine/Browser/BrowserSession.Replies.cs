// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentGrid.Engine.Browser;

/// <summary>Runs a bounded, offline response in a browser separate from workspace tabs.</summary>
internal sealed partial class BrowserSession
{
    /// <summary>Removes clipboard, peer networking, device and nested frame APIs before any application script.</summary>
    internal const string Isolation = """
        (() => {
          const hide = (obj, key) => Object.defineProperty(obj,key,{value:undefined, configurable:false, writable:false});
          for (const key of ["RTCPeerConnection","webkitRTCPeerConnection","WebTransport","WebSocket","Worker","SharedWorker",
            "open","showOpenFilePicker","showSaveFilePicker","showDirectoryPicker","SpeechRecognition","webkitSpeechRecognition"]) hide(window,key);
          for (const key of ["clipboard","mediaDevices","serial","usb","bluetooth","hid","share","geolocation"]) hide(Navigator.prototype,key);
          hide(Document.prototype,"execCommand");
          for (const name of ["copy","paste","cut","drop","dragstart","contextmenu"]) {
            addEventListener(name,e=>{ e.preventDefault(); e.stopImmediatePropagation(); },true);
          }
        })();
        """;

    /// <summary>Fixed pixel width.</summary>
    internal const int ReplyWidth = 760;

    /// <summary>Fixed pixel height.</summary>
    internal const int ReplyHeight = 420;

    /// <summary>Assign Chromium a dedicated opaque site before creating the sandboxed child.</summary>
    private const string ReplySite = "data:text/html,offline";

    /// <summary>Maximum size per content field.</summary>
    private const int ReplyLimit = 65_536;

    /// <summary>Configures a blank target before injecting the trusted wrapper and its opaque sandbox.</summary>
    /// <param name="html">Untrusted, inert until placed in the sandbox.</param>
    /// <param name="result">Tool response object or empty string.</param>
    /// <param name="tools">Whether a host-mediated request can be proposed.</param>
    /// <param name="token">Setup lifetime.</param>
    /// <returns>The owned tab.</returns>
    /// <exception cref="InvalidOperationException">Only a fresh offline session accepts bounded replies.</exception>
    internal async Task<BrowserTab> OpenReplyAsync(string html, string result, bool tools, CancellationToken token)
    {
        if (!Offline || !_tabs.IsEmpty || Encoding.UTF8.GetByteCount(html) > ReplyLimit || Encoding.UTF8.GetByteCount(result) > ReplyLimit)
        {
            throw new InvalidOperationException("An interactive reply requires a fresh offline browser and bounded content.");
        }

        var wrapper = ReplyFrame.Build(html, result, tools);
        var created = await _wire.CallAsync("Target.createTarget", new() { ["url"] = Blank }, null, token).ConfigureAwait(false);
        var target = created.GetProperty(TargetKey).GetString()!;
        try
        {
            var session = await Attachment(target).Task.WaitAsync(AttachTimeout, token).ConfigureAwait(false);
            var tab = new BrowserTab(target, session, new(Blank));
            _tabs[session] = tab;
            await ConfigureAsync(tab, ReplyWidth, ReplyHeight, token).ConfigureAwait(false);
            var navigation = await CallAsync(tab, "Page.navigate", new() { ["url"] = ReplySite }, token).ConfigureAwait(false);
            await AwaitDocumentAsync(tab, navigation.GetProperty("loaderId").GetString(), token).ConfigureAwait(false);
            await IsolateAsync(tab, token).ConfigureAwait(false);
            var tree = await CallAsync(tab, "Page.getFrameTree", null, token).ConfigureAwait(false);
            var frame = tree.GetProperty("frameTree").GetProperty("frame").GetProperty("id").GetString();
            JsonObject content = new() { ["frameId"] = frame, [nameof(html)] = wrapper };
            _ = await CallAsync(tab, "Page.setDocumentContent", content, token).ConfigureAwait(false);
            return tab;
        }
        catch
        {
            await DiscardAsync(target).ConfigureAwait(false);
            throw;
        }
        finally
        {
            _ = _attachments.TryRemove(target, out _);
        }
    }

    /// <summary>Polls the trusted wrapper for a proposed tool invocation.</summary>
    /// <param name="tab">Offline tab.</param>
    /// <param name="token">Operation lifetime.</param>
    /// <returns>The pending request, if any.</returns>
    internal async Task<string> PendingReplyAsync(BrowserTab tab, CancellationToken token)
    {
        var value = await EvaluateReplyAsync(tab, "globalThis.takeRequest()", token).ConfigureAwait(false);
        return value.GetString() ?? string.Empty;
    }

    /// <summary>Sends a reviewed tool result back to the requesting sandbox.</summary>
    /// <param name="tab">Offline tab.</param>
    /// <param name="response">Bounded JSON-RPC response.</param>
    /// <param name="token">Operation lifetime.</param>
    /// <returns>Response delivery.</returns>
    /// <exception cref="InvalidDataException">The response exceeds the limit.</exception>
    internal async Task AnswerReplyAsync(BrowserTab tab, string response, CancellationToken token)
    {
        if (Encoding.UTF8.GetByteCount(response) > ReplyLimit)
        {
            throw new InvalidDataException("The tool response exceeds the interactive reply limit.");
        }

        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(response));
        var expression = $"globalThis.answerRequest(JSON.parse(new TextDecoder().decode(Uint8Array.from(atob('{encoded}'),x=>x.charCodeAt(0)))));true";
        _ = await EvaluateReplyAsync(tab, expression, token).ConfigureAwait(false);
    }

    /// <summary>Denies network traffic and installs restrictions on all future documents.</summary>
    /// <param name="tab">Offline tab.</param>
    /// <param name="token">Operation lifetime.</param>
    /// <returns>Configuration completion.</returns>
    private async Task IsolateAsync(BrowserTab tab, CancellationToken token)
    {
        JsonObject limits = new() { ["offline"] = true, ["latency"] = 0, ["downloadThroughput"] = 0, ["uploadThroughput"] = 0 };
        _ = await CallAsync(tab, "Network.emulateNetworkConditions", limits, token).ConfigureAwait(false);
        _ = await CallAsync(tab, "Network.setBlockedURLs", new() { ["urls"] = new JsonArray("*") }, token).ConfigureAwait(false);
        _ = await CallAsync(tab, "Fetch.enable", new() { ["patterns"] = new JsonArray(new JsonObject { ["urlPattern"] = "*" }) }, token).ConfigureAwait(false);
        _ = await CallAsync(tab, "Page.addScriptToEvaluateOnNewDocument", new() { ["source"] = Isolation }, token).ConfigureAwait(false);
    }

    /// <summary>Runs only trusted bridge commands in the outer frame.</summary>
    /// <param name="tab">Offline page.</param>
    /// <param name="expression">Fixed host expression.</param>
    /// <param name="token">Operation lifetime.</param>
    /// <returns>The returned primitive.</returns>
    /// <exception cref="InvalidOperationException">The requested page is outside the session.</exception>
    private async Task<JsonElement> EvaluateReplyAsync(BrowserTab tab, string expression, CancellationToken token)
    {
        Require(tab);
        if (!Offline)
        {
            throw new InvalidOperationException("Only offline reply frames support the app bridge.");
        }

        JsonObject args = new() { [nameof(expression)] = expression, ["returnByValue"] = true };
        var result = await CallAsync(tab, "Runtime.evaluate", args, token).ConfigureAwait(false);
        return result.GetProperty(nameof(result)).GetProperty("value");
    }
}
