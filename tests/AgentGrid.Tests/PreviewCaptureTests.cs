// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using AgentGrid.App.Services;
using AgentGrid.Tests.Fakes;
using SkiaSharp;

namespace AgentGrid.Tests;

/// <summary>Exercises opted-in context, redacted pixels and retesting in an owned Chromium.</summary>
internal sealed class PreviewCaptureTests
{
    /// <summary>Changes the current URL without leaving the owned loopback fixture.</summary>
    private const string Navigate = "history.pushState({},'', '/different'); true";

    /// <summary>The length of the PNG signature.</summary>
    private const int SignatureLength = 8;

    /// <summary>The injected selection has predictable layout and conspicuous private pixels.</summary>
    private const string Page = """
        document.body.style.margin = '0';
        document.body.innerHTML = `<section data-source-location="src/Test.tsx:12:4"
          style="position:relative;width:240px;height:120px;background:rgb(0,255,0)" onclick="void 0">
          <button title="private-attribute">private-text</button>
          <input value="private-value" data-private style="position:absolute;left:80px;top:40px;width:80px;height:40px;border:0;padding:0;background:rgb(255,0,255)">
          <script>window.privateScript = 'private-script';</script>
        </section>`;
        true
        """;

    /// <summary>The sample lies inside the private field, away from its edges.</summary>
    private const int PrivateX = 100;

    /// <summary>The private field's vertical sample coordinate.</summary>
    private const int PrivateY = 60;

    /// <summary>The sample lies on an unobstructed part of the green selection.</summary>
    private const int VisibleCoordinate = 110;

    /// <summary>Each context action reads only its bounded, sanitized category.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task LiveContextIsSanitized()
    {
        var executable = BrowserPath();
        if (executable is null)
        {
            return;
        }

        await using var fixture = new PreviewFixture();
        using var browser = new PreviewBrowser();
        await browser.OpenAsync(executable, fixture.Address, true, true);
        _ = await browser.EvaluateAsync(Page);
        var selection = await PickAsync(browser, "section");
        await Assert.That(await PreviewContext.ReadAsync(browser, selection, "selector")).IsEqualTo(selection.Target);
        await Assert.That(await PreviewContext.ReadAsync(browser, selection, "source")).IsEqualTo("src/Test.tsx:12:4");
        var html = await PreviewContext.ReadAsync(browser, selection, "html");
        await Assert.That(html).IsEqualTo("<section><button></button></section>");
        await Assert.That(html).DoesNotContain("private");
        await Assert.That(html).DoesNotContain("onclick");
        var styles = await PreviewContext.ReadAsync(browser, selection, "styles");
        await Assert.That(styles).Contains("width: 240px;");
        await Assert.That(styles).Contains("background-color: rgb(0, 255, 0);");
        await Assert.That(styles).DoesNotContain("private");
        await Assert.That(() => PreviewContext.ReadAsync(browser, selection, "cookies")).Throws<ArgumentException>();
        _ = await browser.EvaluateAsync(Navigate);
        await Assert.That(() => PreviewContext.ReadAsync(browser, selection, "html")).Throws<InvalidOperationException>();
    }

    /// <summary>Real screenshots preserve public pixels and mask private fields in every recorded frame.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task LivePixelsRedactPrivateFields()
    {
        var executable = BrowserPath();
        if (executable is null)
        {
            return;
        }

        await using var fixture = new PreviewFixture();
        using var browser = new PreviewBrowser();
        await browser.OpenAsync(executable, fixture.Address, true, true);
        _ = await browser.EvaluateAsync(Page);
        var selection = await PickAsync(browser, "section");
        var still = await PreviewPixels.CaptureAsync(browser, selection, false, CancellationToken.None);
        await Assert.That(still.Length).IsEqualTo(1);
        await CheckPixelsAsync(still[0]);
        var frames = await PreviewPixels.CaptureAsync(browser, selection, true, CancellationToken.None);
        await Assert.That(frames.Length).IsGreaterThan(1);
        foreach (var frame in frames)
        {
            await CheckPixelsAsync(frame);
        }

        _ = await browser.EvaluateAsync(Navigate);
        await Assert.That(() => PreviewPixels.CaptureAsync(browser, selection, false, CancellationToken.None)).Throws<InvalidOperationException>();
    }

    /// <summary>Reloading reacquires the live target and rejects the previously reviewed document.</summary>
    /// <returns>The test operation.</returns>
    [Test]
    internal async Task LiveRetestReplacesSelection()
    {
        var executable = BrowserPath();
        if (executable is null)
        {
            return;
        }

        await using var fixture = new PreviewFixture();
        using var browser = new PreviewBrowser();
        await browser.OpenAsync(executable, fixture.Address, true, true);
        var original = await PickAsync(browser, "button");
        var refreshed = await PreviewRetest.ReloadAsync(browser, original);
        await Assert.That(refreshed.Target).IsEqualTo(original.Target);
        await Assert.That(refreshed.Document).IsNotEqualTo(original.Document);
        await browser.ValidateAsync(refreshed);
        await Assert.That(() => browser.ValidateAsync(original)).Throws<InvalidOperationException>();
        await Assert.That(() => PreviewRetest.ReloadAsync(browser, original)).Throws<InvalidOperationException>();
        _ = await browser.EvaluateAsync(Navigate);
        await Assert.That(() => PreviewRetest.ReloadAsync(browser, refreshed)).Throws<InvalidOperationException>();
    }

    /// <summary>Requires the explicit installed-browser opt-in used by the existing preview integration test.</summary>
    /// <returns>The installed executable, or null when the integration test is skipped.</returns>
    private static string? BrowserPath()
    {
        var executable = Environment.GetEnvironmentVariable("AGENTGRID_PREVIEW_BROWSER");
        if (string.IsNullOrEmpty(executable))
        {
            Skip.Test("Set AGENTGRID_PREVIEW_BROWSER to an installed Chromium executable for live preview capture tests.");
            return null;
        }

        return executable;
    }

    /// <summary>Uses the real picker rather than manufacturing a selection.</summary>
    /// <param name="browser">The owned live browser.</param>
    /// <param name="tag">The fixture element to select.</param>
    /// <returns>The picked selection.</returns>
    private static async Task<PreviewSelection> PickAsync(PreviewBrowser browser, string tag)
    {
        await browser.PickAsync(false);
        _ = await browser.EvaluateAsync(
            $"document.querySelector('{tag}').dispatchEvent(new PointerEvent('pointerdown',{{bubbles:true,clientX:4,clientY:5}}));"
            + $"document.querySelector('{tag}').dispatchEvent(new PointerEvent('pointerup',{{bubbles:true,clientX:4,clientY:5}})); true");
        return await browser.ReadAsync();
    }

    /// <summary>Decodes actual PNG bytes and inspects public and private sample pixels.</summary>
    /// <param name="bytes">One captured PNG frame.</param>
    /// <returns>The pixel assertions.</returns>
    private static async Task CheckPixelsAsync(byte[] bytes)
    {
        await Assert.That(Convert.ToHexString(bytes.AsSpan(0, SignatureLength))).IsEqualTo("89504E470D0A1A0A");
        using var bitmap = SKBitmap.Decode(bytes);
        await Assert.That(bitmap).IsNotNull();
        await Assert.That(bitmap.GetPixel(VisibleCoordinate, VisibleCoordinate)).IsEqualTo(new(0, byte.MaxValue, 0));
        await Assert.That(bitmap.GetPixel(PrivateX, PrivateY)).IsEqualTo(SKColors.Black);
    }
}
