// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.App.ViewModels;
using AgentGrid.App.Views;
using AgentGrid.Tests.Fakes;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace AgentGrid.Tests;

/// <summary>Checks local preview privacy, consent and isolated browsing.</summary>
internal sealed class PreviewTests
{
    /// <summary>The fixture rectangle left edge.</summary>
    private const int Left = 4;

    /// <summary>The fixture rectangle top edge.</summary>
    private const int Top = 5;

    /// <summary>The fixture rectangle width.</summary>
    private const int SelectionWidth = 120;

    /// <summary>The fixture rectangle height.</summary>
    private const int SelectionHeight = 40;

    /// <summary>The number of named text controls.</summary>
    private const int TextControlCount = 4;

    /// <summary>Only explicitly included files appear and their temporary copies are removed with the draft.</summary>
    /// <returns>The composer checks.</returns>
    [Test]
    internal async Task StagesOnlyApprovedAttachments()
    {
        using var folder = new TestFolder();
        using var composer = new ComposerViewModel(folder.Path);
        var files = new Dictionary<string, byte[][]>();
        composer.AddPreview("Bounds only", files);
        await Assert.That(composer.Attachments).IsEmpty();
        const string Source = "src/Example.cs:7";
        files.Add("source", ["src/Example.cs:7"u8.ToArray()]);
        composer.AddPreview("With reviewed source", files);
        await Assert.That(composer.Attachments.Count).IsEqualTo(1);
        var path = composer.Attachments[0].FilePath;
        await Assert.That(await File.ReadAllTextAsync(path)).IsEqualTo(Source);
        await Assert.That(composer.Prompt).DoesNotContain(Source);
        composer.Clear();
        await Assert.That(File.Exists(path)).IsFalse();
    }

    /// <summary>Nonlocal and credential-bearing addresses cannot be opened.</summary>
    /// <param name="address">The rejected address.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("https://example.com")]
    [Arguments("file:///tmp/test.html")]
    [Arguments("http://localhost.example.com")]
    [Arguments("http://user:secret@localhost:3000")]
    [Arguments("http://localhost:3000/#secret")]
    [Arguments("http://192.168.1.1")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal async Task RejectsUnsafeAddress(string address) =>
        await Assert.That(() => PreviewSelection.LocalUrl(address)).Throws<ArgumentException>();

    /// <summary>Literal loopback URLs work on every platform.</summary>
    /// <param name="address">The local address.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("http://localhost:3000/")]
    [Arguments("http://127.0.0.1:8080/")]
    [Arguments("https://[::1]:5000/")]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal async Task AcceptsLoopback(string address) =>
        await Assert.That(PreviewSelection.LocalUrl(address).AbsoluteUri).IsEqualTo(address);

    /// <summary>Only reviewed geometry, origin and the user note enter the task.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task ReviewRequiresConsentAndRedactsUrl()
    {
        var selection = new PreviewSelection("http://localhost:3000/private?token=secret", "document", "button:nth-child(1)", Left, Top, SelectionWidth, SelectionHeight);
        await Assert.That(() => selection.Review("Make it larger", false)).Throws<InvalidOperationException>();
        await Assert.That(() => selection.Review(string.Empty, true)).Throws<InvalidOperationException>();
        var review = selection.Review("Make it larger", true);
        await Assert.That(review).Contains("http://localhost:3000");
        await Assert.That(review).Contains("button:nth-child(1)");
        await Assert.That(review).DoesNotContain("secret");
        await Assert.That(review).DoesNotContain("/private");
        await Assert.That(() => (selection with { Width = double.NaN }).Review("Change", true)).Throws<InvalidOperationException>();
    }

    /// <summary>Connecting and reading both fail closed before opening.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task BrowserRequiresExplicitConnection()
    {
        using var browser = new PreviewBrowser();
        await Assert.That(() => browser.OpenAsync("missing", "http://localhost:3000/", false)).Throws<InvalidOperationException>();
        await Assert.That(() => browser.OpenAsync("missing", "http://localhost:3000/", true)).Throws<ArgumentException>();
        await Assert.That(() => browser.ReadAsync()).Throws<InvalidOperationException>();
    }

    /// <summary>The theme-aware review controls have names and keyboard focus.</summary>
    /// <param name="dark">Whether to use the dark theme.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task ReviewIsAccessible(bool dark) => HeadlessApp.RunAsync(async () =>
    {
        using var window = new PreviewWindow(static (_, _) => { }) { RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light };
        window.Show();
        try
        {
            List<TextBox> inputs = [];
            foreach (var visual in window.GetVisualDescendants())
            {
                if (visual is TextBox input)
                {
                    inputs.Add(input);
                }
            }

            await Assert.That(inputs.Count).IsEqualTo(TextControlCount);
            foreach (var input in inputs)
            {
                await Assert.That(string.IsNullOrEmpty(AutomationProperties.GetName(input))).IsFalse();
            }

            await Assert.That(inputs[0].Focus()).IsTrue();
            window.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.None, null);
            await Assert.That(inputs[1].IsFocused).IsTrue();
            await Pictures.SaveAsync(window, dark ? "issue-10-dark" : "issue-10-light");
        }
        finally
        {
            window.Close();
        }
    });

    /// <summary>A real opt-in headless browser picks geometry, rejects fields and invalidates navigation.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task IsolatedBrowserSelection()
    {
        var executable = Environment.GetEnvironmentVariable("AGENTGRID_PREVIEW_BROWSER");
        if (string.IsNullOrEmpty(executable))
        {
            Skip.Test("Set AGENTGRID_PREVIEW_BROWSER to an installed Chromium executable for the isolated headless integration test.");
            return;
        }

        await using var fixture = new PreviewFixture();
        using var browser = new PreviewBrowser();
        await browser.OpenAsync(executable, fixture.Address, true, true);
        await browser.PickAsync(false);
        _ = await browser.EvaluateAsync(
            "document.querySelector('button').dispatchEvent(new PointerEvent('pointerdown',{bubbles:true,clientX:4,clientY:5}));"
            + "document.querySelector('button').dispatchEvent(new PointerEvent('pointerup',{bubbles:true,clientX:4,clientY:5})); true");
        var selection = await browser.ReadAsync();
        await Assert.That(selection.Target).Contains("button:nth-child");
        await Assert.That(selection.Width).IsGreaterThan(0);
        await browser.ValidateAsync(selection);
        _ = await browser.EvaluateAsync("localStorage.setItem('preview-fixture','secret'); true");
        using (var other = new PreviewBrowser())
        {
            await other.OpenAsync(executable, fixture.Address, true, true);
            var stored = await other.EvaluateAsync("localStorage.getItem('preview-fixture')");
            await Assert.That(stored.ValueKind).IsEqualTo(System.Text.Json.JsonValueKind.Null);
        }

        await browser.PickAsync(false);
        _ = await browser.EvaluateAsync(
            "document.querySelector('input').dispatchEvent(new PointerEvent('pointerdown',{bubbles:true}));"
            + "document.querySelector('input').dispatchEvent(new PointerEvent('pointerup',{bubbles:true})); true");
        await Assert.That(() => browser.ReadAsync()).Throws<InvalidOperationException>();
        await browser.PickAsync(true);
        _ = await browser.EvaluateAsync(
            "document.body.dispatchEvent(new PointerEvent('pointerdown',{bubbles:true,clientX:10,clientY:20}));"
            + "document.body.dispatchEvent(new PointerEvent('pointerup',{bubbles:true,clientX:80,clientY:90})); true");
        await Assert.That((await browser.ReadAsync()).Target).IsEqualTo("region");
        await Assert.That(() => browser.ValidateAsync(selection)).Throws<InvalidOperationException>();
        _ = await browser.EvaluateAsync("history.pushState({},'', '/different'); true");
        await Assert.That(() => browser.ReadAsync()).Throws<InvalidOperationException>();
        _ = await browser.EvaluateAsync("new Promise(resolve => { addEventListener('popstate',()=>resolve(true),{once:true}); history.back(); })");
        await Assert.That(() => browser.ReadAsync()).Throws<InvalidOperationException>();
        await fixture.StopAsync();
        using var unavailable = new PreviewBrowser();
        await Assert.That(() => unavailable.OpenAsync(executable, fixture.Address, true, true)).Throws<InvalidOperationException>();
    }
}
