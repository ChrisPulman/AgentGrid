// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using SkiaSharp;

namespace AgentGrid.Tests;

/// <summary>Checks real browser handling of the served document and media headers.</summary>
internal sealed class BrowserDocumentTests
{
    /// <summary>Loads a complete document in an isolated browser profile.</summary>
    /// <param name="pdf">True for PDF, false for PCM audio.</param>
    /// <returns>The browser verification.</returns>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    internal async Task RendersSnapshot(bool pdf)
    {
        var executable = Environment.GetEnvironmentVariable("AGENTGRID_PREVIEW_BROWSER");
        if (string.IsNullOrEmpty(executable))
        {
            Skip.Test("Set AGENTGRID_PREVIEW_BROWSER to run native PDF and media checks.");
            return;
        }

        using var snapshot = MediaPreview.Start(pdf ? "preview.pdf" : "preview.wav", pdf ? Pdf() : Audio());
        using var browser = new PreviewBrowser();
        await browser.OpenAsync(executable, snapshot.Address.AbsoluteUri, true, true);
        const int attempts = 30;
        var loaded = false;
        for (var index = 0; index < attempts; index++)
        {
            if (pdf
                ? await HasRenderedPageAsync(browser)
                : (await browser.EvaluateAsync("document.querySelector('audio,video')?.duration === 1")).GetBoolean())
            {
                loaded = true;
                break;
            }

            const int milliseconds = 100;
            await Task.Delay(milliseconds);
        }

        var state = await browser.EvaluateAsync("document.contentType + ' ' + document.body?.innerText?.slice(0, 80) + ' ' + document.querySelector('audio,video')?.error?.message");
        await Assert.That(loaded).IsTrue().Because($"Expected native PDF viewer or one second of decoded audio. Browser returned {state.GetString()}");
    }

    /// <summary>Checks the actual fixture colour independently of the browser's private PDF viewer markup.</summary>
    /// <param name="browser">The isolated browser showing the test document.</param>
    /// <returns>Whether the document has painted a solid region of the expected colour.</returns>
    private static async Task<bool> HasRenderedPageAsync(PreviewBrowser browser)
    {
        if (!(await browser.EvaluateAsync("document.contentType === 'application/pdf'")).GetBoolean())
        {
            return false;
        }

        var result = await browser.CommandAsync("Page.captureScreenshot", new() { ["format"] = "png" });
        using var frame = SKBitmap.Decode(result.GetProperty("data").GetBytesFromBase64());
        const int step = 16;
        for (var y = step; y < frame.Height - step; y += step)
        {
            for (var x = step; x < frame.Width - step; x += step)
            {
                if (MatchesPage(frame.GetPixel(x, y))
                    && MatchesPage(frame.GetPixel(x + step, y))
                    && MatchesPage(frame.GetPixel(x, y + step))
                    && MatchesPage(frame.GetPixel(x + step, y + step)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>PDF renderers can round a channel down by one when converting to device RGB.</summary>
    /// <param name="pixel">A sample from the rendered frame.</param>
    /// <returns>Whether the sample matches the opaque test page.</returns>
    private static bool MatchesPage(SKColor pixel)
    {
        const int tolerance = 1;
        var page = SKColors.SteelBlue;
        return pixel.Alpha == page.Alpha
            && Math.Abs(pixel.Red - page.Red) <= tolerance
            && Math.Abs(pixel.Green - page.Green) <= tolerance
            && Math.Abs(pixel.Blue - page.Blue) <= tolerance;
    }

    /// <summary>Generates a single native vector page in memory.</summary>
    /// <returns>The PDF fixture.</returns>
    private static byte[] Pdf()
    {
        using var stream = new MemoryStream();
        using var document = SKDocument.CreatePdf(stream);
        const int size = 256;
        var canvas = document.BeginPage(size, size);
        canvas.Clear(SKColors.SteelBlue);
        document.EndPage();
        document.Close();
        return stream.ToArray();
    }

    /// <summary>Creates a one-second mono PCM fixture.</summary>
    /// <returns>The WAVE fixture.</returns>
    private static byte[] Audio()
    {
        const int formatLength = 16;
        const short bits = 8;
        const int samples = 8000;
        const int headerSize = 36;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("RIFF"u8);
        writer.Write(headerSize + samples);
        writer.Write("WAVEfmt "u8);
        writer.Write(formatLength);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(samples);
        writer.Write(samples);
        writer.Write((short)1);
        writer.Write(bits);
        writer.Write("data"u8);
        writer.Write(samples);
        writer.Write(new byte[samples]);
        return stream.ToArray();
    }
}
