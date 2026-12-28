// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using AgentGrid.App.Services;
using AgentGrid.Tests.Fakes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace AgentGrid.Tests;

/// <summary>Verifies application motion preferences and contrast in both standard palettes.</summary>
[NotInParallel]
internal sealed class MotionTests
{
    /// <summary>The WCAG AA threshold for ordinary text.</summary>
    private const double TextContrast = 4.5;

    /// <summary>The WCAG AA threshold for visible control boundaries.</summary>
    private const double BoundaryContrast = 3.0;

    /// <summary>The WCAG ambient light correction.</summary>
    private const double AmbientLight = 0.05;

    /// <summary>The red component's luminance contribution.</summary>
    private const double RedWeight = 0.2126;

    /// <summary>The green component's luminance contribution.</summary>
    private const double GreenWeight = 0.7152;

    /// <summary>The blue component's luminance contribution.</summary>
    private const double BlueWeight = 0.0722;

    /// <summary>The largest eight-bit component.</summary>
    private const double ComponentMaximum = 255.0;

    /// <summary>The sRGB linear transfer threshold.</summary>
    private const double LinearThreshold = 0.04045;

    /// <summary>The sRGB linear transfer divisor.</summary>
    private const double LinearDivisor = 12.92;

    /// <summary>The sRGB nonlinear transfer offset.</summary>
    private const double TransferOffset = 0.055;

    /// <summary>The sRGB nonlinear transfer divisor.</summary>
    private const double TransferDivisor = 1.055;

    /// <summary>The sRGB transfer exponent.</summary>
    private const double TransferExponent = 2.4;

    /// <summary>Busy indicators remain semantically indeterminate and their templates restore.</summary>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task BusyIndicatorsRestore() => HeadlessApp.RunAsync(static async () =>
    {
        var app = Application.Current!;
        var progress = new ProgressBar { IsIndeterminate = true };
        var panel = new StackPanel { Children = { progress } };
        var window = new Window { Content = panel };
        window.Show();
        progress.ApplyTemplate();
        var original = progress.Template;
        try
        {
            MotionSettings.Apply(app, true);
            MotionSettings.Apply(app, true);
            window.UpdateLayout();
            progress.ApplyTemplate();
            await Assert.That(progress.Template).IsNotNull();
            await Assert.That(progress.IsIndeterminate).IsTrue();
            await Assert.That(ReferenceEquals(progress.Template, original)).IsFalse();
            await Assert.That(progress.Transitions).IsNull();
            var lateProgress = new ProgressBar { IsIndeterminate = true };
            panel.Children.Add(lateProgress);
            window.UpdateLayout();
            lateProgress.ApplyTemplate();
            await Assert.That(ReferenceEquals(lateProgress.Template, progress.Template)).IsTrue();
            MotionSettings.Apply(app, false);
            window.UpdateLayout();
            progress.ApplyTemplate();
            await Assert.That(ReferenceEquals(progress.Template, original)).IsTrue();
        }
        finally
        {
            MotionSettings.Apply(app, false);
            window.Close();
        }
    });

    /// <summary>Normal text and status labels meet WCAG AA across the standard surfaces.</summary>
    /// <param name="dark">Whether to verify the dark palette.</param>
    /// <returns>The asynchronous test.</returns>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal Task StandardPaletteContrast(bool dark) => HeadlessApp.RunAsync(async () =>
    {
        var theme = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        string[] surfaces = ["WindowBrush", "PanelBrush", "RaisedBrush", "CodeBrush"];
        string[] labels = ["TextBrush", "QuietBrush", "AccentBrush", "IdleBrush", "BusyBrush", "GoodBrush", "WarningBrush", "BadBrush"];
        foreach (var surface in surfaces)
        {
            foreach (var label in labels)
            {
                await Assert.That(Contrast(Color(label, theme), Color(surface, theme))).IsGreaterThanOrEqualTo(TextContrast);
            }

            await Assert.That(Contrast(Color("LineBrush", theme), Color(surface, theme))).IsGreaterThanOrEqualTo(BoundaryContrast);
        }

        await Assert.That(Contrast(Color("OnAccentBrush", theme), Color("AccentBrush", theme))).IsGreaterThanOrEqualTo(TextContrast);
    });

    /// <summary>Reads an actual brush from the application's theme resources.</summary>
    /// <param name="key">The brush resource name.</param>
    /// <param name="theme">The theme to inspect.</param>
    /// <returns>The opaque palette color.</returns>
    private static Color Color(string key, ThemeVariant theme)
    {
        _ = Application.Current!.Resources.TryGetResource(key, theme, out var resource);
        return ((ISolidColorBrush)resource!).Color;
    }

    /// <summary>Computes the WCAG contrast ratio.</summary>
    /// <param name="first">The first color.</param>
    /// <param name="second">The second color.</param>
    /// <returns>The ratio from one to twenty-one.</returns>
    private static double Contrast(Color first, Color second)
    {
        var a = Luminance(first);
        var b = Luminance(second);
        return (Math.Max(a, b) + AmbientLight) / (Math.Min(a, b) + AmbientLight);
    }

    /// <summary>Computes relative luminance in linear sRGB.</summary>
    /// <param name="color">The opaque color.</param>
    /// <returns>The relative luminance.</returns>
    private static double Luminance(Color color) => (Linear(color.R) * RedWeight) + (Linear(color.G) * GreenWeight) + (Linear(color.B) * BlueWeight);

    /// <summary>Converts an sRGB component to linear light.</summary>
    /// <param name="component">The eight-bit component.</param>
    /// <returns>The linear component.</returns>
    private static double Linear(byte component)
    {
        var value = component / ComponentMaximum;
        return value <= LinearThreshold ? value / LinearDivisor : Math.Pow((value + TransferOffset) / TransferDivisor, TransferExponent);
    }
}
