// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentGrid.Engine.Browser;

/// <summary>Enforces document scope independently of the address bar.</summary>
internal sealed partial class BrowserSession
{
    /// <summary>Handles the ordered stream from the owned browser.</summary>
    /// <param name="method">Protocol event.</param>
    /// <param name="data">Event payload.</param>
    /// <param name="session">Optional page session.</param>
    private void OnEvent(string method, JsonElement data, string? session)
    {
        if (method == "Target.attachedToTarget")
        {
            Attached(data);
            return;
        }

        if (session is null || !_tabs.TryGetValue(session, out var tab))
        {
            return;
        }

        switch (method)
        {
            case "Page.lifecycleEvent" when data.GetProperty("name").GetString() == "load":
                {
                    tab.Loaded = data.GetProperty("loaderId").GetString();
                    break;
                }

            case "Fetch.requestPaused":
                {
                    CheckDocument(tab, data);
                    break;
                }

            case "Page.fileChooserOpened":
                {
                    tab.Blocked = true;
                    break;
                }

            case "Page.javascriptDialogOpening":
                {
                    _ = RespondAsync(tab, "Page.handleJavaScriptDialog", new() { ["accept"] = false });
                    break;
                }

            case "Page.frameNavigated":
                {
                    CheckFrame(tab, data.GetProperty("frame"));
                    break;
                }

            default:
                {
                    tab.Diagnostics.Observe(method, data);
                    break;
                }
        }
    }

    /// <summary>Never releases popups or unsolicited document targets.</summary>
    /// <param name="data">Browser attachment event.</param>
    private void Attached(JsonElement data)
    {
        var info = data.GetProperty("targetInfo");
        var target = info.GetProperty(TargetKey).GetString()!;
        if (info.TryGetProperty("openerId", out _) || info.GetProperty("url").GetString() is not (Blank or ""))
        {
            _ = DiscardAsync(target);
            return;
        }

        _ = Attachment(target).TrySetResult(data.GetProperty("sessionId").GetString()!);
    }

    /// <summary>Blocks unapproved documents, including redirected requests.</summary>
    /// <param name="tab">Initiating page.</param>
    /// <param name="data">Paused request.</param>
    private void CheckDocument(BrowserTab tab, JsonElement data)
    {
        const string Request = "requestId";
        JsonObject args = new() { [Request] = data.GetProperty(Request).GetString() };
        var url = data.GetProperty("request").GetProperty("url").GetString();
        if (!Offline && Uri.TryCreate(url, UriKind.Absolute, out var uri) && BrowserAddress.Matches(tab.Origin, uri))
        {
            _ = RespondAsync(tab, "Fetch.continueRequest", args);
            return;
        }

        tab.Blocked = true;
        args["errorReason"] = "Aborted";
        _ = RespondAsync(tab, "Fetch.failRequest", args);
    }

    /// <summary>Closes unexpected top-level documents that do not generate network requests.</summary>
    /// <param name="tab">Page being checked.</param>
    /// <param name="frame">Committed frame.</param>
    private void CheckFrame(BrowserTab tab, JsonElement frame)
    {
        var url = frame.GetProperty("url").GetString();
        if (frame.TryGetProperty("parentId", out _) || (Offline && url == ReplySite) || url is Blank or "chrome-error://chromewebdata/")
        {
            return;
        }

        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && BrowserAddress.Matches(tab.Origin, uri))
        {
            return;
        }

        tab.Blocked = true;
        _ = DiscardAsync(tab.Target);
    }

    /// <summary>Resolves an intercepted page event without blocking the receive loop.</summary>
    /// <param name="tab">Initiating page.</param>
    /// <param name="method">Scoped response.</param>
    /// <param name="args">Protocol parameters.</param>
    /// <returns>Completion of the response.</returns>
    private async Task RespondAsync(BrowserTab tab, string method, JsonObject args)
    {
        try
        {
            _ = await CallAsync(tab, method, args, _stop.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or OperationCanceledException)
        {
            tab.Blocked = true;
        }
    }

    /// <summary>Closes an unwanted or partially configured target.</summary>
    /// <param name="target">Target from the owned process.</param>
    /// <returns>Completion of cleanup.</returns>
    private async Task DiscardAsync(string target)
    {
        foreach (var entry in _tabs)
        {
            if (entry.Value.Target == target)
            {
                _ = _tabs.TryRemove(entry.Key, out _);
            }
        }

        try
        {
            _ = await _wire.CallAsync("Target.closeTarget", new() { [TargetKey] = target }, null, _stop.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or OperationCanceledException)
        {
            // The target remains paused or the owning process is already stopping.
        }
    }
}
