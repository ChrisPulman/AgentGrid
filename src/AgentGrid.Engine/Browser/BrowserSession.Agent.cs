// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentGrid.Engine.Browser;

/// <summary>Executes only bounded operations after the owner approves their exact arguments.</summary>
internal sealed partial class BrowserSession
{
    /// <summary>Snapshot node name field.</summary>
    private const string AgentNodeName = "nodeName";

    /// <summary>Snapshot backend identity field.</summary>
    private const string AgentBackendNodeId = "backendNodeId";

    /// <summary>DOM node identity field.</summary>
    private const string AgentNodeId = "nodeId";

    /// <summary>Standard input element name.</summary>
    private const string AgentInputTag = "INPUT";

    /// <summary>Maximum inspected document size.</summary>
    private const int AgentNodeLimit = 20_000;

    /// <summary>Maximum returned target count.</summary>
    private const int AgentTargetLimit = 100;

    /// <summary>Binary JPEG bound preserving a four MiB base64 bound.</summary>
    private const int AgentScreenshotBytes = 3 * 1_024 * 1_024;

    /// <summary>Name and value entries per attribute.</summary>
    private const int AgentAttributeStride = 2;

    /// <summary>Bounding box width position.</summary>
    private const int AgentWidthOffset = 2;

    /// <summary>Bounding box height position.</summary>
    private const int AgentHeightOffset = 3;

    /// <summary>Divisor used to find a control's center.</summary>
    private const int AgentCenterDivisor = 2;

    /// <summary>Labels that identify sensitive controls.</summary>
    private static readonly string[] AgentPrivateLabels = ["password", "passwd", "secret", "token", "credential", "credit", "private", "api-key", "apikey", "api_key"];

    /// <summary>Runs one previously approved operation without evaluating page scripts.</summary>
    /// <param name="tab">Explicitly selected owned tab.</param>
    /// <param name="action">Exact operation displayed during consent.</param>
    /// <param name="token">Approval lifetime cancellation.</param>
    /// <returns>Bounded plain text or a base64 JPEG.</returns>
    /// <exception cref="InvalidOperationException">Unsafe, stale or ambiguous target.</exception>
    internal async Task<string> ExecuteAsync(BrowserTab tab, BrowserAction action, CancellationToken token)
    {
        if (RepositoryBrowsing)
        {
            throw new InvalidOperationException("Repository browsing is reserved for local user interaction.");
        }

        ArgumentNullException.ThrowIfNull(action);
        token.ThrowIfCancellationRequested();
        Require(tab);
        RequireAgentPage(tab);
        if (action.Kind == "status")
        {
            await LocationAsync(tab, token).ConfigureAwait(false);
            RequireAgentPage(tab);
            return "Browser tab is open inside its approved origin.";
        }

        if (action.Kind == "navigate")
        {
            await NavigateAsync(tab, action.Address!, token).ConfigureAwait(false);
            RequireAgentPage(tab);
            return "Navigation completed inside the approved origin.";
        }

        JsonObject options = new() { ["computedStyles"] = new JsonArray(), ["includePaintOrder"] = false, ["includeDOMRects"] = true };
        var snapshot = await CallAsync(tab, "DOMSnapshot.captureSnapshot", options, token).ConfigureAwait(false);
        var documents = snapshot.GetProperty("documents");
        if (documents.GetArrayLength() != 1)
        {
            throw new InvalidOperationException("Agent operations require a single document.");
        }

        var document = documents[0];
        var nodes = document.GetProperty("nodes");
        var strings = snapshot.GetProperty("strings");
        if (nodes.GetProperty(AgentNodeName).GetArrayLength() > AgentNodeLimit)
        {
            throw new InvalidOperationException("The page exceeds the structural inspection limit.");
        }

        RequireAgentPage(tab);
        if (action.Kind == "inspect")
        {
            return InspectAgentPage(document, strings, action);
        }

        if (action.Kind == "screenshot")
        {
            return await CaptureAgentAsync(tab, nodes, strings, token).ConfigureAwait(false);
        }

        if (action.Kind == "click")
        {
            await ClickAgentAsync(tab, action, nodes, strings, token).ConfigureAwait(false);
            await LocationAsync(tab, token).ConfigureAwait(false);
            return "Click completed.";
        }

        if (action.Kind == "type")
        {
            await TypeAgentAsync(tab, action, nodes, strings, token).ConfigureAwait(false);
            await LocationAsync(tab, token).ConfigureAwait(false);
            return "Text inserted into the focused public control.";
        }

        throw new InvalidOperationException("Unsupported browser operation.");
    }

    /// <summary>Rejects blocked or out-of-scope documents before exposing page information.</summary>
    /// <param name="tab">Owned page.</param>
    /// <exception cref="InvalidOperationException">The document is unavailable.</exception>
    private static void RequireAgentPage(BrowserTab tab)
    {
        if (tab.Blocked || !Uri.TryCreate(tab.Url, UriKind.Absolute, out var address) || !BrowserAddress.Matches(tab.Origin, address))
        {
            throw new InvalidOperationException("The browser tab is blocked or outside its approved origin.");
        }
    }

    /// <summary>Reads one attribute without exposing its value to the caller.</summary>
    /// <param name="nodes">Snapshot node table.</param>
    /// <param name="strings">Shared string table.</param>
    /// <param name="index">Node index.</param>
    /// <param name="name">Attribute name.</param>
    /// <returns>Attribute value, or null when absent.</returns>
    private static string? AgentAttribute(JsonElement nodes, JsonElement strings, int index, string name)
    {
        var attributes = nodes.GetProperty("attributes")[index];
        for (var offset = 0; offset + 1 < attributes.GetArrayLength(); offset += AgentAttributeStride)
        {
            if (strings[attributes[offset].GetInt32()].GetString() == name)
            {
                return strings[attributes[offset + 1].GetInt32()].GetString();
            }
        }

        return null;
    }

    /// <summary>Checks an element and its ancestors for private or file controls.</summary>
    /// <param name="nodes">Snapshot node table.</param>
    /// <param name="strings">Shared string table.</param>
    /// <param name="index">Node index.</param>
    /// <returns>Whether interaction or disclosure must be refused.</returns>
    private static bool AgentPrivate(JsonElement nodes, JsonElement strings, int index)
    {
        var parents = nodes.GetProperty("parentIndex");
        while (index >= 0)
        {
            var type = AgentAttribute(nodes, strings, index, "type");
            var autocomplete = AgentAttribute(nodes, strings, index, "autocomplete");
            if (AgentRestricted(nodes, strings, index) || string.Equals(type, "password", StringComparison.OrdinalIgnoreCase) || string.Equals(type, "file", StringComparison.OrdinalIgnoreCase)
                || AgentPrivateMetadata(nodes, strings, index)
                || (autocomplete is not null && autocomplete is not ("on" or "off")))
            {
                return true;
            }

            index = parents[index].GetInt32();
        }

        return false;
    }

    /// <summary>Excludes embedded content and additional privacy markers.</summary>
    /// <param name="nodes">Snapshot nodes.</param>
    /// <param name="strings">Shared strings.</param>
    /// <param name="index">Current element.</param>
    /// <returns>Whether the element is private.</returns>
    private static bool AgentRestricted(JsonElement nodes, JsonElement strings, int index) =>
        strings[nodes.GetProperty(AgentNodeName)[index].GetInt32()].GetString() is "IFRAME" or "FRAME" or "EMBED" or "OBJECT"
        || AgentAttribute(nodes, strings, index, "data-secret") is not null || AgentAttribute(nodes, strings, index, "data-no-share") is not null
        || AgentAttribute(nodes, strings, index, "data-agentgrid-private") is not null;

    /// <summary>Recognizes private markings and labels on one node.</summary>
    /// <param name="nodes">Snapshot node table.</param>
    /// <param name="strings">Shared string table.</param>
    /// <param name="index">Node index.</param>
    /// <returns>Whether the node is marked private.</returns>
    private static bool AgentPrivateMetadata(JsonElement nodes, JsonElement strings, int index) =>
        AgentAttribute(nodes, strings, index, "data-private") is not null || AgentAttribute(nodes, strings, index, "data-sensitive") is not null
        || string.Equals(AgentAttribute(nodes, strings, index, "aria-hidden"), "true", StringComparison.OrdinalIgnoreCase)
        || AgentSensitive(AgentAttribute(nodes, strings, index, "name")) || AgentSensitive(AgentAttribute(nodes, strings, index, "id"))
        || AgentSensitive(AgentAttribute(nodes, strings, index, "aria-label")) || AgentSensitive(AgentAttribute(nodes, strings, index, "placeholder"));

    /// <summary>Recognizes commonly labelled sensitive controls without returning their contents.</summary>
    /// <param name="value">Control identification metadata.</param>
    /// <returns>Whether the control must stay private.</returns>
    private static bool AgentSensitive(string? value) => value is not null && Array.Exists(AgentPrivateLabels, label => value.Contains(label, StringComparison.OrdinalIgnoreCase));

    /// <summary>Determines whether a structural node is a public interaction target.</summary>
    /// <param name="nodes">Snapshot node table.</param>
    /// <param name="strings">Shared string table.</param>
    /// <param name="index">Node index.</param>
    /// <returns>Whether the node is eligible for inspection and clicking.</returns>
    private static bool AgentTarget(JsonElement nodes, JsonElement strings, int index)
    {
        var tag = strings[nodes.GetProperty(AgentNodeName)[index].GetInt32()].GetString();
        return tag is "A" or "BUTTON" or AgentInputTag or "TEXTAREA" or "SELECT"
            && AgentAttribute(nodes, strings, index, "disabled") is null && !AgentPrivate(nodes, strings, index);
    }

    /// <summary>Formats only bounded public target structure and viewport coordinates.</summary>
    /// <param name="document">Top-level snapshot document.</param>
    /// <param name="strings">Shared string table.</param>
    /// <param name="action">Approved viewport.</param>
    /// <returns>Structural target list without control values or document text.</returns>
    private static string InspectAgentPage(JsonElement document, JsonElement strings, BrowserAction action)
    {
        var nodes = document.GetProperty("nodes");
        var layout = document.GetProperty("layout");
        var indices = layout.GetProperty("nodeIndex");
        var bounds = layout.GetProperty("bounds");
        var scrollX = document.GetProperty("scrollOffsetX").GetDouble();
        var scrollY = document.GetProperty("scrollOffsetY").GetDouble();
        var result = new StringBuilder("Visible public controls (viewport CSS coordinates; values omitted):");
        var count = 0;
        for (var index = 0; index < indices.GetArrayLength() && count < AgentTargetLimit; index++)
        {
            var node = indices[index].GetInt32();
            if (!AgentTarget(nodes, strings, node))
            {
                continue;
            }

            var box = bounds[index];
            var x = box[0].GetDouble() - scrollX;
            var y = box[1].GetDouble() - scrollY;
            var width = box[AgentWidthOffset].GetDouble();
            var height = box[AgentHeightOffset].GetDouble();
            if (width <= 0 || height <= 0 || x < 0 || y < 0 || x + width > action.Width || y + height > action.Height)
            {
                continue;
            }

            _ = result.Append('\n').Append(strings[nodes.GetProperty(AgentNodeName)[node].GetInt32()].GetString());
            _ = result.Append(" x=").Append(((int)(x + (width / AgentCenterDivisor))).ToString(CultureInfo.InvariantCulture));
            _ = result.Append(" y=").Append(((int)(y + (height / AgentCenterDivisor))).ToString(CultureInfo.InvariantCulture));
            count++;
        }

        return result.ToString();
    }

    /// <summary>Matches a protocol backend node to its current top-level snapshot.</summary>
    /// <param name="nodes">Snapshot node table.</param>
    /// <param name="backend">Protocol backend node identity.</param>
    /// <returns>Unique snapshot index.</returns>
    /// <exception cref="InvalidOperationException">The target changed or is in another frame.</exception>
    private static int AgentNode(JsonElement nodes, int backend)
    {
        var ids = nodes.GetProperty(AgentBackendNodeId);
        for (var index = 0; index < ids.GetArrayLength(); index++)
        {
            if (ids[index].GetInt32() == backend)
            {
                return index;
            }
        }

        throw new InvalidOperationException("The target changed or belongs to an unsupported frame.");
    }

    /// <summary>Checks a control's optional navigation destination.</summary>
    /// <param name="tab">Owned page.</param>
    /// <param name="href">Optional link address.</param>
    /// <exception cref="InvalidOperationException">The destination leaves the approved origin.</exception>
    private static void RequireAgentLink(BrowserTab tab, string? href)
    {
        if (href is not null && (!Uri.TryCreate(new(tab.Url), href, out var destination) || !BrowserAddress.Matches(tab.Origin, destination)))
        {
            throw new InvalidOperationException("The link leaves the approved origin.");
        }
    }

    /// <summary>Identifies the standard controls that accept public plain text.</summary>
    /// <param name="nodes">Snapshot node table.</param>
    /// <param name="strings">Shared string table.</param>
    /// <param name="index">Node index.</param>
    /// <returns>Whether this is a supported text control.</returns>
    private static bool AgentTextControl(JsonElement nodes, JsonElement strings, int index)
    {
        var tag = strings[nodes.GetProperty(AgentNodeName)[index].GetInt32()].GetString();
        var type = AgentAttribute(nodes, strings, index, "type");
        return tag == "TEXTAREA" || (tag == AgentInputTag && type is null or "text" or "search");
    }

    /// <summary>Captures one bounded frame after excluding private document contents.</summary>
    /// <param name="tab">Owned page.</param>
    /// <param name="nodes">Snapshot node table.</param>
    /// <param name="strings">Shared string table.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>A bounded base64 JPEG.</returns>
    /// <exception cref="InvalidOperationException">The screenshot would disclose private content or exceed its limit.</exception>
    private async Task<string> CaptureAgentAsync(BrowserTab tab, JsonElement nodes, JsonElement strings, CancellationToken token)
    {
        for (var index = 0; index < nodes.GetProperty(AgentNodeName).GetArrayLength(); index++)
        {
            if (AgentPrivate(nodes, strings, index))
            {
                throw new InvalidOperationException("A screenshot cannot expose a page containing private controls.");
            }
        }

        var bytes = await CaptureAsync(tab, token).ConfigureAwait(false);
        if (bytes.Length > AgentScreenshotBytes)
        {
            throw new InvalidOperationException("The screenshot exceeds the 4 MiB limit.");
        }

        RequireAgentPage(tab);
        return Convert.ToBase64String(bytes);
    }

    /// <summary>Clicks only a currently hit-tested public standard control.</summary>
    /// <param name="tab">Owned page.</param>
    /// <param name="action">Approved viewport coordinates.</param>
    /// <param name="nodes">Snapshot node table.</param>
    /// <param name="strings">Shared string table.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>Completion of the click.</returns>
    /// <exception cref="InvalidOperationException">Unsafe or ambiguous target.</exception>
    private async Task ClickAgentAsync(BrowserTab tab, BrowserAction action, JsonElement nodes, JsonElement strings, CancellationToken token)
    {
        var hit = await CallAsync(tab, "DOM.getNodeForLocation", new() { ["x"] = action.X, ["y"] = action.Y, ["includeUserAgentShadowDOM"] = false }, token).ConfigureAwait(false);
        var index = AgentNode(nodes, hit.GetProperty(AgentBackendNodeId).GetInt32());
        var parents = nodes.GetProperty("parentIndex");
        var candidate = -1;
        while (index >= 0)
        {
            if (AgentPrivate(nodes, strings, index))
            {
                throw new InvalidOperationException("Private controls and file controls cannot be clicked.");
            }

            if (AgentTarget(nodes, strings, index))
            {
                if (candidate >= 0)
                {
                    throw new InvalidOperationException("The click target is ambiguous.");
                }

                candidate = index;
            }

            index = parents[index].GetInt32();
        }

        if (candidate < 0 || AgentAttribute(nodes, strings, candidate, "download") is not null || AgentAttribute(nodes, strings, candidate, "for") is not null)
        {
            throw new InvalidOperationException("The click must target one public control without file actions.");
        }

        RequireAgentLink(tab, AgentAttribute(nodes, strings, candidate, "href"));
        RequireAgentPage(tab);
        JsonObject args = new() { ["type"] = "mousePressed", ["x"] = action.X, ["y"] = action.Y, ["button"] = "left", ["clickCount"] = 1 };
        _ = await CallAsync(tab, "Input.dispatchMouseEvent", args, token).ConfigureAwait(false);
        args["type"] = "mouseReleased";
        _ = await CallAsync(tab, "Input.dispatchMouseEvent", args, token).ConfigureAwait(false);
        RequireAgentPage(tab);
    }

    /// <summary>Inserts plain text only into the currently focused public text control.</summary>
    /// <param name="tab">Owned page.</param>
    /// <param name="action">Approved exact text.</param>
    /// <param name="nodes">Snapshot node table.</param>
    /// <param name="strings">Shared string table.</param>
    /// <param name="token">Cancellation.</param>
    /// <returns>Completion of text insertion.</returns>
    /// <exception cref="InvalidOperationException">Focus is unsafe or unavailable.</exception>
    private async Task TypeAgentAsync(BrowserTab tab, BrowserAction action, JsonElement nodes, JsonElement strings, CancellationToken token)
    {
        var document = await CallAsync(tab, "DOM.getDocument", new() { ["depth"] = 0 }, token).ConfigureAwait(false);
        JsonObject query = new() { [AgentNodeId] = document.GetProperty("root").GetProperty(AgentNodeId).GetInt32(), ["selector"] = ":focus" };
        var selected = await CallAsync(tab, "DOM.querySelector", query, token).ConfigureAwait(false);
        var id = selected.GetProperty(AgentNodeId).GetInt32();
        if (id == 0)
        {
            throw new InvalidOperationException("Focus one public text control before typing.");
        }

        var description = await CallAsync(tab, "DOM.describeNode", new() { [AgentNodeId] = id }, token).ConfigureAwait(false);
        var index = AgentNode(nodes, description.GetProperty("node").GetProperty(AgentBackendNodeId).GetInt32());
        if (AgentPrivate(nodes, strings, index) || !AgentTextControl(nodes, strings, index)
            || AgentAttribute(nodes, strings, index, "readonly") is not null || AgentAttribute(nodes, strings, index, "disabled") is not null)
        {
            throw new InvalidOperationException("Typing requires a public editable text control; private controls are refused.");
        }

        RequireAgentPage(tab);
        _ = await CallAsync(tab, "Input.insertText", new() { ["text"] = action.Text }, token).ConfigureAwait(false);
        RequireAgentPage(tab);
    }
}
