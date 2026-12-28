// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using SkiaSharp;

namespace AgentGrid.Tests;

/// <summary>Checks snapshot comparison safety, absence states and actual native rendering.</summary>
[NotInParallel]
internal sealed class ReviewPairViewTests
{
    /// <summary>The normal comparison window width.</summary>
    private const int PictureWidth = 900;

    /// <summary>The comparison window height.</summary>
    private const int PictureHeight = 520;

    /// <summary>The narrow comparison window width.</summary>
    private const int NarrowWidth = 360;

    /// <summary>The decoded image width.</summary>
    private const int ImageWidth = 128;

    /// <summary>The decoded image height.</summary>
    private const int ImageHeight = 64;

    /// <summary>The lossless encoder quality.</summary>
    private const int Quality = 100;

    /// <summary>The expected comparison side count.</summary>
    private const int SideCount = 2;

    /// <summary>An HTML snapshot above its byte limit.</summary>
    private const int OversizedHtml = (1024 * 1024) + 1;

    /// <summary>An image snapshot above its byte limit.</summary>
    private const int OversizedImage = (16 * 1024 * 1024) + 1;

    /// <summary>The common image fixture path.</summary>
    private const string ImagePath = "report.png";

    /// <summary>The expected malformed snapshot status.</summary>
    private const string InvalidContent = "invalid or unsupported content";

    /// <summary>Supported formats are explicit and case insensitive.</summary>
    /// <param name="path">The format to check.</param>
    /// <param name="expected">Whether it supports visual comparison.</param>
    /// <returns>The format assertion.</returns>
    [Test]
    [Arguments("report.HTML", true)]
    [Arguments("page.htm", true)]
    [Arguments("image.PnG", true)]
    [Arguments("image.jpg", true)]
    [Arguments("image.jpeg", true)]
    [Arguments("image.gif", true)]
    [Arguments("image.bmp", true)]
    [Arguments("image.webp", true)]
    [Arguments("image.ico", true)]
    [Arguments("image.svg", false)]
    [Arguments("report.txt", false)]
    [Arguments("", false)]
    internal async Task SupportsFormats(string path, bool expected) => await Assert.That(ReviewPairView.Supports(path)).IsEqualTo(expected);

    /// <summary>HTML produces only inert selectable text, even for active content and external URLs.</summary>
    /// <param name="theme">The application's color theme.</param>
    /// <returns>The native tree and picture assertions.</returns>
    [Test]
    [Arguments(ThemeChoice.Light)]
    [Arguments(ThemeChoice.Dark)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RendersInertHtml(ThemeChoice theme) => HeadlessApp.RunAsync(async () =>
    {
        using var themes = new ThemeService(Application.Current!, theme);
        var view = new ReviewPairView();
        var before = "<h1>Release draft</h1><script>hidden</script><a href='https://invalid.example'>Read draft</a>"u8.ToArray();
        var after = "<h1>Release ready</h1><img src='https://invalid.example/x'><iframe>hidden</iframe><p>Approved locally</p>"u8.ToArray();
        view.ShowPair("index.html", before, after);
        var window = new Window { Content = view, Width = PictureWidth, Height = PictureHeight };
        window.Show();
        try
        {
            window.UpdateLayout();
            var texts = Descendants<SelectableTextBlock>(view);
            await Assert.That(texts.Count).IsEqualTo(SideCount);
            await Assert.That(texts[0].Text).IsEqualTo("Release draft\nRead draft");
            await Assert.That(texts[1].Text).IsEqualTo("Release ready\nApproved locally");
            await Assert.That(Descendants<Button>(view).Count).IsEqualTo(0);
            var labelled = false;
            foreach (var scroll in Descendants<ScrollViewer>(view))
            {
                labelled |= AutomationProperties.GetName(scroll) == "After snapshot";
            }

            await Assert.That(labelled).IsTrue();
            await Pictures.SaveAsync(window, $"review-html-{theme}");
            window.Width = NarrowWidth;
            window.UpdateLayout();
            await Pictures.SaveAsync(window, $"review-html-narrow-{theme}");
        }
        finally
        {
            window.Close();
        }

        await Assert.That(view.Content).IsNull();
    });

    /// <summary>Images render from bytes and replacement removes images and labels absent sides.</summary>
    /// <returns>The image lifecycle and absence assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RendersImagesAndAbsence() => HeadlessApp.RunAsync(static async () =>
    {
        using var themes = new ThemeService(Application.Current!, ThemeChoice.Dark);
        using var bitmap = new SKBitmap(ImageWidth, ImageHeight);
        bitmap.Erase(SKColors.MediumSeaGreen);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, Quality);
        var view = new ReviewPairView();
        var window = new Window { Content = view, Width = PictureWidth, Height = PictureHeight };
        window.Show();
        try
        {
            view.ShowPair(ImagePath, data.ToArray(), data.ToArray());
            window.UpdateLayout();
            var images = Descendants<Image>(view);
            await Assert.That(images.Count).IsEqualTo(SideCount);
            foreach (var image in images)
            {
                await Assert.That(image.Source).IsNotNull();
                await Assert.That((int)image.Source!.Size.Width).IsEqualTo(ImageWidth);
            }

            await Pictures.SaveAsync(window, "review-image-pair");
            view.ShowPair(ImagePath, null, data.ToArray());
            window.UpdateLayout();
            await Assert.That(Text(view)).Contains("File did not exist before this change.");
            await Assert.That(Descendants<Image>(view).Count).IsEqualTo(1);
            view.ShowPair(ImagePath, data.ToArray(), null);
            window.UpdateLayout();
            await Assert.That(Text(view)).Contains("File is absent after this change.");
            await Pictures.SaveAsync(window, "review-image-deleted");
            view.Clear();
            await Assert.That(view.Content).IsNull();
            view.Clear();
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Malformed, oversized and unsupported snapshots produce explicit local messages.</summary>
    /// <returns>The bounded rendering assertions.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task RejectsUnsafeSnapshots() => HeadlessApp.RunAsync(static async () =>
    {
        var view = new ReviewPairView();
        var window = new Window { Content = view };
        window.Show();
        try
        {
            view.ShowPair("bad.png", [1], []);
            window.UpdateLayout();
            await Assert.That(Text(view)).Contains(InvalidContent);
            view.ShowPair("bad.html", [byte.MaxValue], new byte[OversizedHtml]);
            window.UpdateLayout();
            await Assert.That(Text(view)).Contains(InvalidContent);
            await Assert.That(Text(view)).Contains("size limit");
            view.ShowPair("bad.png", new byte[OversizedImage], null);
            window.UpdateLayout();
            await Assert.That(Text(view)).Contains("size limit");
            view.ShowPair("active.svg", "<svg/>"u8.ToArray(), null);
            window.UpdateLayout();
            await Assert.That(Text(view)).Contains("unavailable for this file type");
            await Assert.That(Descendants<Image>(view).Count).IsEqualTo(0);
            const int oversizedWidth = 8193;
            using var oversized = new SKBitmap(oversizedWidth, 1);
            using var encoded = oversized.Encode(SKEncodedImageFormat.Png, Quality);
            view.ShowPair("wide.png", encoded.ToArray(), null);
            window.UpdateLayout();
            await Assert.That(Text(view)).Contains(InvalidContent);
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>Collects visible status labels from the native tree.</summary>
    /// <param name="view">The attached comparison.</param>
    /// <returns>The combined label text.</returns>
    private static string Text(ReviewPairView view)
    {
        var labels = new List<string?>();
        foreach (var block in Descendants<TextBlock>(view))
        {
            labels.Add(block.Text);
        }

        return string.Join('\n', labels);
    }

    /// <summary>Collects native descendants without repeated LINQ enumeration.</summary>
    /// <typeparam name="T">The control type to collect.</typeparam>
    /// <param name="view">The attached comparison.</param>
    /// <returns>The matching controls.</returns>
    private static List<T> Descendants<T>(ReviewPairView view)
        where T : Control
    {
        var controls = new List<T>();
        foreach (var child in view.GetVisualDescendants())
        {
            if (child is T control)
            {
                controls.Add(control);
            }
        }

        return controls;
    }
}
