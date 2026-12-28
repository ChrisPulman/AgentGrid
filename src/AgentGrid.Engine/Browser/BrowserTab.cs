// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.ComponentModel;

namespace AgentGrid.Engine.Browser;

/// <summary>A single page in one owned browser process.</summary>
/// <param name="target">Owned target ID.</param>
/// <param name="session">Flattened CDP session ID.</param>
/// <param name="address">Initial URL and fixed navigation grant.</param>
internal sealed class BrowserTab(string target, string session, Uri address) : INotifyPropertyChanged
{
    /// <inheritdoc/>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Gets the page label.</summary>
    public string Title { get; private set; } = address.IdnHost;

    /// <summary>Gets the displayed page address.</summary>
    public string Url { get; private set; } = address.AbsoluteUri;

    /// <summary>Gets the page's developer diagnostics.</summary>
    public BrowserDiagnostics Diagnostics { get; } = new();

    /// <summary>Gets the owned target.</summary>
    internal string Target { get; } = target;

    /// <summary>Gets the target session.</summary>
    internal string Session { get; } = session;

    /// <summary>Gets the fixed scope.</summary>
    internal Uri Origin { get; } = address;

    /// <summary>Gets or sets whether navigation was refused.</summary>
    internal bool Blocked { get; set; }

    /// <summary>Gets or sets the last loaded document.</summary>
    internal string? Loaded { get; set; }

    /// <summary>Updates the displayed title and location for a validated document.</summary>
    /// <param name="page">Validated location.</param>
    /// <param name="title">Page title.</param>
    internal void Update(Uri page, string title)
    {
        if (Url != page.AbsoluteUri)
        {
            Url = page.AbsoluteUri;
            PropertyChanged?.Invoke(this, new(nameof(Url)));
        }

        var label = string.IsNullOrWhiteSpace(title) ? page.IdnHost : title;
        if (Title == label)
        {
            return;
        }

        Title = label;
        PropertyChanged?.Invoke(this, new(nameof(Title)));
    }
}
