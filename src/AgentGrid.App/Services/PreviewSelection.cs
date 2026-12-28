// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Net;

namespace AgentGrid.App.Services;

/// <summary>A reviewed structural page annotation without page text or field values.</summary>
/// <param name="Page">The exact page identity, retained locally.</param>
/// <param name="Document">The document identity.</param>
/// <param name="Target">A structural element path or region.</param>
/// <param name="X">The viewport left edge.</param>
/// <param name="Y">The viewport top edge.</param>
/// <param name="Width">The viewport width.</param>
/// <param name="Height">The viewport height.</param>
internal sealed record PreviewSelection(string Page, string Document, string Target, double X, double Y, double Width, double Height)
{
    /// <summary>The largest user-authored note.</summary>
    internal const int MaximumNoteLength = 4000;

    /// <summary>The largest structural path.</summary>
    private const int MaximumTargetLength = 2048;

    /// <summary>Accepts only literal loopback addresses and localhost, without credentials.</summary>
    /// <param name="address">The explicitly chosen URL.</param>
    /// <returns>The validated URL.</returns>
    /// <exception cref="ArgumentException">The URL is outside the local preview boundary.</exception>
    internal static Uri LocalUrl(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0
            || (!string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
                && (!IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) || !IPAddress.IsLoopback(ip))))
        {
            throw new ArgumentException("Choose an http or https loopback URL without credentials or a fragment.", nameof(address));
        }

        return uri;
    }

    /// <summary>Builds the complete text that will enter the task draft.</summary>
    /// <param name="note">The requested change.</param>
    /// <param name="consent">Whether sharing was explicitly approved.</param>
    /// <returns>The annotation.</returns>
    /// <exception cref="InvalidOperationException">Consent, geometry or a valid note is missing.</exception>
    internal string Review(string note, bool consent)
    {
        if (!consent)
        {
            throw new InvalidOperationException("Approve sharing the annotation first.");
        }

        if (string.IsNullOrWhiteSpace(note) || note.Length > MaximumNoteLength || Target.Length > MaximumTargetLength
            || Width <= 0 || Height <= 0 || !double.IsFinite(X + Y + Width + Height))
        {
            throw new InvalidOperationException("Select an element or region and enter a change of at most 4000 characters.");
        }

        var origin = LocalUrl(Page).GetLeftPart(UriPartial.Authority);
        return string.Create(CultureInfo.InvariantCulture, $"""
            Project preview {origin}
            Target {Target}
            Viewport bounds {X:0},{Y:0} {Width:0}×{Height:0}
            Requested change
            {note.Trim()}
            This annotation contains no page text, form values, URL paths or images.
            """);
    }
}
