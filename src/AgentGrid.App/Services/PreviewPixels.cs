// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text.Json;
using System.Text.Json.Nodes;
using SkiaSharp;

namespace AgentGrid.App.Services;

/// <summary>Captures only a reviewed viewport selection with conservative privacy masks.</summary>
internal static class PreviewPixels
{
    /// <summary>The aggregate attachment budget.</summary>
    private const int MaximumBytes = 4 * 1024 * 1024;

    /// <summary>The largest accepted base64 response.</summary>
    private const int MaximumEncodedCharacters = 5_592_404;

    /// <summary>The largest decoded crop area.</summary>
    private const int MaximumPixels = 4_000_000;

    /// <summary>The largest decoded crop side.</summary>
    private const int MaximumSide = 4096;

    /// <summary>The bounded sequence length.</summary>
    private const int RecordingFrames = 6;

    /// <summary>The interval between sequence frames.</summary>
    private const int FrameMilliseconds = 600;

    /// <summary>The outward pixel mask padding.</summary>
    private const int MaskPadding = 2;

    /// <summary>The lossless PNG encoder quality argument.</summary>
    private const int EncodingQuality = 100;

    /// <summary>Installs a bounded privacy snapshot and detects document changes during capture.</summary>
    private const string Prepare = """
        (() => {
          window.__agentGridPixels?.stop();
          const selected=window.__agentGridSelection, element=window.__agentGridElement;
          if (!selected || (selected.target!=='region' && (!element?.isConnected))) return null;
          const sensitive='input,textarea,select,option,[contenteditable],iframe,frame,object,embed,canvas,video,audio,'+
            '[data-private],[data-sensitive],[data-secret],[data-no-share],[data-agentgrid-private],[autocomplete],form,'+
            '[role="textbox"],[role="combobox"],[role="searchbox"]';
          const nodes=Array.from(document.querySelectorAll('*'));
          if (nodes.length>20000) return null;
          const hosts=nodes.filter(n=>n.matches(sensitive)||n.shadowRoot||n.localName.includes('-'));
          if (hosts.length>2048) return null;
          const privateNodes=nodes.filter(n=>hosts.some(h=>h===n||h.contains(n)));
          const path=n=>n===document.documentElement?':root':path(n.parentElement)+' > :nth-child('+
            (Array.from(n.parentElement.children).indexOf(n)+1)+')';
          const rules=hosts.map(n=>path(n));
          const style=document.createElement('style');
          style.textContent=rules.length?rules.map(p=>p+','+p+' *').join(',')+'{visibility:hidden!important}':'';
          document.documentElement.appendChild(style);
          let dirty=false;
          const observer=new MutationObserver(()=>{dirty=true;});
          observer.observe(document,{subtree:true,childList:true,attributes:true,characterData:true});
          const changed=()=>{dirty=true;};
          window.addEventListener('scroll',changed,true); window.addEventListener('resize',changed,true);
          const snapshot=()=>{
            if (dirty || observer.takeRecords().length || !style.isConnected || window.__agentGridSelection!==selected) return null;
            if (selected.target!=='region') {
              if (!element.isConnected || document.querySelector(selected.target)!==element) return null;
              const r=element.getBoundingClientRect();
              if (r.x!==selected.x||r.y!==selected.y||r.width!==selected.width||r.height!==selected.height) return null;
            }
            const {x,y,width,height}=selected;
            if (x<0||y<0||width<=0||height<=0||x+width>innerWidth||y+height>innerHeight) return null;
            if (visualViewport && (visualViewport.scale!==1||visualViewport.offsetLeft!==0||visualViewport.offsetTop!==0)) return null;
            if (privateNodes.some(n=>getComputedStyle(n).visibility!=='hidden')) return null;
            if (hosts.some(n=>n.shadowRoot||n.localName.includes('-'))) return null;
            const masks=privateNodes.flatMap(n=>Array.from(n.getClientRects(),r=>[r.x,r.y,r.width,r.height]));
            if (masks.length>2048) return null;
            return JSON.stringify({x:x+scrollX,y:y+scrollY,width,height,masks});
          };
          const stop=()=>{
            observer.disconnect(); window.removeEventListener('scroll',changed,true); window.removeEventListener('resize',changed,true);
            style.remove(); delete window.__agentGridPixels;
          };
          window.__agentGridPixels={snapshot,stop};
          return snapshot();
        })()
        """;

    /// <summary>Captures a still or six separately encoded PNG frames over approximately three seconds.</summary>
    /// <param name="browser">The owned preview browser.</param>
    /// <param name="selection">The reviewed visible selection.</param>
    /// <param name="recording">Whether to capture six frames.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>The bounded individual PNG attachments.</returns>
    /// <exception cref="InvalidOperationException">Privacy, identity or attachment bounds cannot be verified.</exception>
    internal static async Task<byte[][]> CaptureAsync(PreviewBrowser browser, PreviewSelection selection, bool recording, CancellationToken token)
    {
        var frames = new List<byte[]>();
        var total = 0;
        try
        {
            var count = recording ? RecordingFrames : 1;
            for (var frame = 0; frame < count; frame++)
            {
                var png = await CaptureFrameAsync(browser, selection, token);
                total += png.Length;
                if (total > MaximumBytes)
                {
                    throw new InvalidOperationException("The capture exceeds the four MiB attachment budget. Select a smaller region.");
                }

                frames.Add(png);
                _ = await browser.EvaluateAsync("window.__agentGridPixels?.stop(); true");
                if (frame < count - 1)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(FrameMilliseconds), token);
                }
            }

            return [.. frames];
        }
        finally
        {
            _ = await browser.EvaluateAsync("window.__agentGridPixels?.stop(); true");
        }
    }

    /// <summary>Checks privacy before and after one clipped browser command.</summary>
    /// <param name="browser">The owned preview browser.</param>
    /// <param name="selection">The reviewed selection.</param>
    /// <param name="token">The cancellation token.</param>
    /// <returns>The individually redacted frame.</returns>
    /// <exception cref="InvalidOperationException">The crop cannot be safely captured.</exception>
    private static async Task<byte[]> CaptureFrameAsync(PreviewBrowser browser, PreviewSelection selection, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        await browser.ValidateAsync(selection);
        var before = await browser.EvaluateAsync(Prepare);
        if (before.ValueKind != JsonValueKind.String)
        {
            throw new InvalidOperationException("The visible selection could not be safely masked. Select and review it again.");
        }

        using var snapshot = JsonDocument.Parse(before.GetString()!);
        var bounds = snapshot.RootElement;
        var result = await browser.CommandAsync("Page.captureScreenshot", Parameters(bounds));
        var after = await browser.EvaluateAsync("window.__agentGridPixels?.snapshot() ?? null");
        await browser.ValidateAsync(selection);
        token.ThrowIfCancellationRequested();
        if (after.ValueKind != JsonValueKind.String || before.GetString() != after.GetString())
        {
            throw new InvalidOperationException("The page changed during capture. Select and review it again.");
        }

        var encoded = result.GetProperty("data").GetString()!;
        if (encoded.Length > MaximumEncodedCharacters)
        {
            throw new InvalidOperationException("The captured image exceeds the four MiB attachment budget.");
        }

        return Redact(Convert.FromBase64String(encoded), bounds, selection);
    }

    /// <summary>Builds a bounded viewport-only screenshot command.</summary>
    /// <param name="bounds">The verified document crop geometry.</param>
    /// <returns>The browser command parameters.</returns>
    /// <exception cref="InvalidOperationException">The selection exceeds capture bounds.</exception>
    private static JsonObject Parameters(JsonElement bounds)
    {
        var width = bounds.GetProperty("width").GetDouble();
        var height = bounds.GetProperty("height").GetDouble();
        if (!double.IsFinite(width * height) || width * height > MaximumPixels || width > MaximumSide || height > MaximumSide)
        {
            throw new InvalidOperationException("Select a smaller visible region (at most four million pixels).");
        }

        var x = bounds.GetProperty("x").GetDouble();
        var y = bounds.GetProperty("y").GetDouble();
        var clip = new JsonObject { [nameof(x)] = x, [nameof(y)] = y, [nameof(width)] = width, [nameof(height)] = height, ["scale"] = 1 };
        return new() { ["format"] = "png", ["captureBeyondViewport"] = false, ["fromSurface"] = true, [nameof(clip)] = clip };
    }

    /// <summary>Replaces sensitive pixel rectangles with opaque black before encoding.</summary>
    /// <param name="bytes">The browser PNG.</param>
    /// <param name="bounds">The verified mask geometry.</param>
    /// <param name="selection">The viewport crop.</param>
    /// <returns>The redacted PNG.</returns>
    /// <exception cref="InvalidOperationException">The browser returned invalid or excessive image dimensions.</exception>
    private static byte[] Redact(byte[] bytes, JsonElement bounds, PreviewSelection selection)
    {
        using var stream = new MemoryStream(bytes, false);
        using var codec = SKCodec.Create(stream, out var result);
        if (result != SKCodecResult.Success)
        {
            throw new InvalidOperationException("The browser returned an invalid PNG crop.");
        }

        ValidateDimensions(codec.Info, selection);
        using var bitmap = SKBitmap.Decode(bytes) ?? throw new InvalidOperationException("The browser crop could not be decoded.");
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Color = SKColors.Black, BlendMode = SKBlendMode.Src, IsAntialias = false };
        var scaleX = bitmap.Width / selection.Width;
        var scaleY = bitmap.Height / selection.Height;
        foreach (var mask in bounds.GetProperty("masks").EnumerateArray())
        {
            var left = Math.Floor((mask[0].GetDouble() - selection.X) * scaleX) - MaskPadding;
            var top = Math.Floor((mask[1].GetDouble() - selection.Y) * scaleY) - MaskPadding;
            var right = Math.Ceiling((mask[0].GetDouble() + mask[2].GetDouble() - selection.X) * scaleX) + MaskPadding;
            var bottom = Math.Ceiling((mask[1].GetDouble() + mask[3].GetDouble() - selection.Y) * scaleY) + MaskPadding;
            canvas.DrawRect(new((float)left, (float)top, (float)right, (float)bottom), paint);
        }

        canvas.Flush();
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, EncodingQuality);
        return encoded.ToArray();
    }

    /// <summary>Rejects oversized images and browser responses that do not match the requested crop.</summary>
    /// <param name="info">The encoded image header.</param>
    /// <param name="selection">The reviewed crop.</param>
    /// <exception cref="InvalidOperationException">The returned dimensions are invalid.</exception>
    private static void ValidateDimensions(SKImageInfo info, PreviewSelection selection)
    {
        if (info.Width <= 0 || info.Height <= 0 || info.Width > MaximumSide || info.Height > MaximumSide
            || (long)info.Width * info.Height > MaximumPixels
            || Math.Abs(info.Width - selection.Width) > 1 || Math.Abs(info.Height - selection.Height) > 1)
        {
            throw new InvalidOperationException("The browser returned an invalid or oversized crop.");
        }
    }
}
