// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentGrid.Engine.Browser;

/// <summary>Builds the trusted, deliberately narrow broker around an opaque reply document.</summary>
internal static partial class ReplyFrame
{
    /// <summary>Creates an isolated reply and a single-request MCP Apps bridge.</summary>
    /// <param name="html">Untrusted reply HTML.</param>
    /// <param name="result">A JSON tool result, or an empty string when absent.</param>
    /// <param name="tools">Whether this reply may request its server's tools.</param>
    /// <returns>A complete trusted host document.</returns>
    internal static string Build(string html, string result, bool tools)
    {
        var child = "<!doctype html><html><head><meta charset=\"utf-8\">"
            + "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; "
            + "img-src data:; connect-src 'none'; frame-src 'none'; worker-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'; navigate-to 'none'\">"
            + "<script>" + BrowserSession.Isolation + "</script></head><body>" + html + "</body></html>";
        var resultJson = "\"\"";
        try
        {
            if (JsonNode.Parse(result) is JsonObject parsed)
            {
                resultJson = parsed.ToJsonString();
            }
        }
        catch (JsonException)
        {
            // Missing or malformed results confer no data or capabilities.
        }

        return "<!doctype html><html><head><meta charset=\"utf-8\">"
            + "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; "
            + "frame-src 'self'; img-src data:; connect-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'\">"
            + "<style>html,body,iframe{margin:0;width:100%;height:100%;border:0;overflow:hidden}</style></head><body>"
            + "<iframe id=\"reply\" title=\"MCP tool reply\" sandbox=\"allow-scripts\" referrerpolicy=\"no-referrer\" "
            + "allow=\"camera 'none'; microphone 'none'; geolocation 'none'; clipboard-read 'none'; clipboard-write 'none'; display-capture 'none'; "
            + "fullscreen 'none'; payment 'none'; usb 'none'; serial 'none'; hid 'none'; bluetooth 'none'; publickey-credentials-get 'none'; "
            + "accelerometer 'none'; gyroscope 'none'; magnetometer 'none'; midi 'none'; screen-wake-lock 'none'; xr-spatial-tracking 'none'\"></iframe><script>\n"
            + Broker + "(" + Quote(child) + ",JSON.parse(" + Quote(resultJson) + ")," + (tools ? "true" : "false") + ");\n</script></body></html>";
    }

    /// <summary>Encodes a JavaScript string without permitting HTML script termination.</summary>
    /// <param name="text">String data.</param>
    /// <returns>A quoted JSON string literal.</returns>
    private static string Quote(string text) => $"\"{JsonEncodedText.Encode(text)}\"";
}
