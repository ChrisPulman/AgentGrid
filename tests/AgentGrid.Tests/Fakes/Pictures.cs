// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;

namespace AgentGrid.Tests.Fakes;

/// <summary>Takes pictures of the application's window.</summary>
internal static class Pictures
{
    /// <summary>The variable that names a folder for the pictures.</summary>
    private const string Variable = "AGENTGRID_PICTURES";

    /// <summary>How long bindings and layout may take.</summary>
    private static readonly TimeSpan _settle = TimeSpan.FromMilliseconds(100);

    /// <summary>Draws the window, and saves the picture when a folder for pictures is set.</summary>
    /// <param name="window">The window.</param>
    /// <param name="name">The name of the picture.</param>
    /// <returns>A task that ends when the picture is saved.</returns>
    internal static async Task SaveAsync(Window window, string name)
    {
        // Let bindings and layout finish.
        await Task.Delay(_settle);
        using var picture = window.CaptureRenderedFrame();
        await Assert.That(picture).IsNotNull();
        if (Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } folder)
        {
            picture!.Save(Path.Combine(folder, $"{name}.png"), PngBitmapEncoderOptions.Default);
        }
    }
}
