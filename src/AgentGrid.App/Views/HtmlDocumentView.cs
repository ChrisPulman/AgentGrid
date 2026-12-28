// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Text;
using Avalonia.Controls;
using Avalonia.Media;

namespace AgentGrid.App.Views;

/// <summary>Reads limited HTML as native selectable text without creating a browser or loading resources.</summary>
internal static class HtmlDocumentView
{
    /// <summary>The maximum accepted UTF-8 document size.</summary>
    private const int MaximumBytes = 1024 * 1024;

    /// <summary>Rejects invalid surrogate sequences in an editor buffer.</summary>
    private static readonly UTF8Encoding _utf8 = new(false, true);

    /// <summary>Creates a bounded native reading view with no executable markup, styling or resource URLs.</summary>
    /// <param name="text">The local HTML editor buffer.</param>
    /// <returns>Selectable plain text with simple block and list boundaries.</returns>
    /// <exception cref="IOException">The buffer exceeds 1 MiB or contains invalid UTF-8 text.</exception>
    internal static Control Render(string text)
    {
        try
        {
            if (text.Length > MaximumBytes || _utf8.GetByteCount(text) > MaximumBytes)
            {
                throw new IOException("Open at most 1 MiB of HTML for the native reading preview.");
            }
        }
        catch (EncoderFallbackException exception)
        {
            throw new IOException("The HTML buffer must contain valid UTF-8 text.", exception);
        }

        return new SelectableTextBlock { Text = HtmlReadingText.Read(text), TextWrapping = TextWrapping.Wrap };
    }
}
