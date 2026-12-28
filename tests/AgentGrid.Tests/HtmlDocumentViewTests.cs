// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AgentGrid.Tests;

/// <summary>Checks inert native HTML reading without browser controls or resource loading.</summary>
[NotInParallel]
internal sealed class HtmlDocumentViewTests
{
    /// <summary>The native preview window width.</summary>
    private const int PictureWidth = 740;

    /// <summary>The native preview window height.</summary>
    private const int PictureHeight = 520;

    /// <summary>Plain HTML becomes selectable native paragraphs, lists and literal decoded entities.</summary>
    /// <returns>The native control and readable text assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReadsNativeText() => HeadlessApp.RunAsync(static async () =>
    {
        var control = HtmlDocumentView.Render("<h1>Heading</h1><p>Hello <strong>reader</strong> &amp; team.</p><ul><li>First</li><li>Second</li></ul><pre>  x\n    y</pre>");
        await Assert.That(control is SelectableTextBlock).IsTrue();
        var text = (SelectableTextBlock)control;
        await Assert.That(text.Text).IsEqualTo("Heading\nHello reader & team.\n• First\n• Second\n  x\n    y");
        await Assert.That(text.TextWrapping).IsEqualTo(TextWrapping.Wrap);
    });

    /// <summary>Active, embedded and form contents never become visible text or executable UI.</summary>
    /// <param name="tag">The excluded element.</param>
    /// <returns>The suppression assertions.</returns>
    [Test]
    [Arguments("script")]
    [Arguments("style")]
    [Arguments("iframe")]
    [Arguments("object")]
    [Arguments("svg")]
    [Arguments("math")]
    [Arguments("template")]
    [Arguments("form")]
    [Arguments("head")]
    [Arguments("textarea")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task OmitsActiveElements(string tag) => HeadlessApp.RunAsync(async () =>
    {
        var control = (SelectableTextBlock)HtmlDocumentView.Render($"<p>Before</p><{tag.ToUpperInvariant()}>hidden-active-content</{tag}><p>After</p>");
        await Assert.That(control.Text).IsEqualTo("Before\nAfter");
    });

    /// <summary>URLs, event handlers, CSS, remote fonts, images and refresh directives are discarded with attributes.</summary>
    /// <returns>The inert visible label assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task DropsAttributesAndResourceUrls() => HeadlessApp.RunAsync(static async () =>
    {
        const string html = "<meta http-equiv='refresh' content='0;url=https://hidden.invalid/refresh'>"
            + "<link rel='stylesheet' href='https://hidden.invalid/style'><img src='file:///hidden.png' onerror='active()'>"
            + "<a href='javascript:active()' style='background:url(https://hidden.invalid/image)' onclick='active()'>Read this</a>"
            + "<p title='https://hidden.invalid/title' data-value='> quoted'>Visible paragraph</p>";
        var control = (SelectableTextBlock)HtmlDocumentView.Render(html);
        await Assert.That(control.Text).IsEqualTo("Read this\nVisible paragraph");
        await Assert.That(control.ContextMenu).IsNull();
        await Assert.That(control.Styles).IsEmpty();
    });

    /// <summary>Entity decoding never feeds escaped markup back through the HTML reader.</summary>
    /// <returns>The literal text assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task EncodedMarkupStaysLiteral() => HeadlessApp.RunAsync(static async () =>
    {
        var control = (SelectableTextBlock)HtmlDocumentView.Render("<p>&lt;script&gt;literal&lt;/script&gt; &#x41; &amp; &#0;</p>");
        await Assert.That(control.Text).StartsWith("<script>literal</script> A &");
        await Assert.That(control.Text).DoesNotContain("\0");
    });

    /// <summary>Missing closing markup cannot expose an active body or attribute payload.</summary>
    /// <param name="html">The malformed document.</param>
    /// <returns>The conservative extraction assertion.</returns>
    [Test]
    [Arguments("<p>Visible</p><script>hidden")]
    [Arguments("<p>Visible</p><!-- hidden")]
    [Arguments("<p>Visible</p><a href='https://hidden.invalid unfinished")]
    [Arguments("<p>Visible</p><form><form>hidden</form>also hidden</form>")]
    [Arguments("<p>Visible</p><head><script>var x = '</head>'; hidden</script>still hidden</head>")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task MalformedMarkupFailsClosed(string html) => HeadlessApp.RunAsync(async () =>
    {
        var control = (SelectableTextBlock)HtmlDocumentView.Render(html);
        await Assert.That(control.Text).IsEqualTo("Visible");
    });

    /// <summary>Input bytes, displayed characters and markup work all have explicit limits.</summary>
    /// <returns>The input and rendering bounds assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task BoundsDocuments() => HeadlessApp.RunAsync(static async () =>
    {
        const int tooLarge = (1024 * 1024) + 1;
        await Assert.That(static () => HtmlDocumentView.Render(new('x', tooLarge))).Throws<IOException>();
        const int multibyteLength = 400_000;
        await Assert.That(static () => HtmlDocumentView.Render(new('界', multibyteLength))).Throws<IOException>();
        const int longText = 300_000;
        var text = (SelectableTextBlock)HtmlDocumentView.Render(new('x', longText));
        const int maximumShown = (256 * 1024) + 100;
        await Assert.That(text.Text!.Length).IsLessThan(maximumShown);
        await Assert.That(text.Text).Contains("[HTML preview truncated.]");
        const int tags = 11_000;
        var markup = string.Concat(Enumerable.Repeat("<i></i>", tags));
        var bounded = (SelectableTextBlock)HtmlDocumentView.Render(markup);
        await Assert.That(bounded.Text).Contains("[HTML preview truncated.]");
    });

    /// <summary>The native reading view draws without a browser and records an optional guide picture.</summary>
    /// <returns>The rendered-frame assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RendersReadingPreview() => HeadlessApp.RunAsync(static async () =>
    {
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Light);
        var reading = HtmlDocumentView.Render("<h1>Local HTML reading</h1><p>This preview uses native selectable text.</p><ul><li>Read paragraphs</li><li>Keep active content out</li></ul>");
        var window = new Window { Content = reading, Width = PictureWidth, Height = PictureHeight };
        window.Show();
        try
        {
            await Pictures.SaveAsync(window, "html-native-reading");
        }
        finally
        {
            window.Close();
        }
    });
}
