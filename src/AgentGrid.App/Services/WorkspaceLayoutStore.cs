// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AgentGrid.Core.Security;

namespace AgentGrid.App.Services;

/// <summary>Stores validated workspace layouts in private files keyed by project identity.</summary>
/// <param name="folder">The master's local state folder.</param>
internal sealed class WorkspaceLayoutStore(string folder)
{
    /// <summary>The smallest useful panel height.</summary>
    private const double MinimumHeight = 120;

    /// <summary>The largest retained panel height.</summary>
    private const double MaximumHeight = 1_200;

    /// <summary>The smallest retained group fraction.</summary>
    private const double MinimumRatio = 0.1;

    /// <summary>The largest retained group fraction.</summary>
    private const double MaximumRatio = 0.9;

    /// <summary>The most tabs retained in either group.</summary>
    private const int MaximumTabs = 32;

    /// <summary>The maximum key or target length.</summary>
    private const int MaximumText = 4_096;

    /// <summary>The largest accepted layout file in bytes.</summary>
    private const int MaximumBytes = 256 * 1_024;

    /// <summary>Checks the target according to its tab kind.</summary>
    /// <param name="tab">The tab to inspect.</param>
    /// <returns>Whether it can be restored.</returns>
    internal static bool ValidTab(WorkspaceTab? tab) => tab is not null && (tab.Kind switch
    {
        "file" => ValidFile(tab.Target),
        "url" => ValidUrl(tab.Target),
        "diff" or "terminal" => tab.Target is { Length: 0 },
        _ => false,
    });

    /// <summary>Loads one validated layout or safely returns a closed empty layout.</summary>
    /// <param name="key">The project identity.</param>
    /// <returns>The saved layout or the default.</returns>
    internal WorkspaceLayout Load(string key)
    {
        if (!ValidText(key, allowEmpty: false))
        {
            return new();
        }

        try
        {
            using var stream = new FileStream(FilePath(key), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length is <= 0 or > MaximumBytes)
            {
                return new();
            }

            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            var layout = JsonSerializer.Deserialize(bytes, WorkspaceLayoutJson.Default.WorkspaceLayout);
            return Valid(layout) ? layout! : new();
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new();
        }
    }

    /// <summary>Persists one valid layout without storing terminal session contents.</summary>
    /// <param name="key">The project identity.</param>
    /// <param name="layout">The layout to save.</param>
    /// <exception cref="ArgumentException">The project key or layout is invalid.</exception>
    internal void Save(string key, WorkspaceLayout layout)
    {
        if (!ValidText(key, allowEmpty: false) || !Valid(layout))
        {
            throw new ArgumentException("The workspace key or layout is invalid.");
        }

        var bytes = JsonSerializer.SerializeToUtf8Bytes(layout, WorkspaceLayoutJson.Default.WorkspaceLayout);
        if (bytes.Length > MaximumBytes)
        {
            throw new ArgumentException("The workspace layout is too large.", nameof(layout));
        }

        PrivateFile.CreateFolder(folder);
        PrivateFile.Write(FilePath(key), bytes);
    }

    /// <summary>Checks all layout bounds and tab targets.</summary>
    /// <param name="layout">The candidate.</param>
    /// <returns>Whether the entire layout is safe to restore.</returns>
    private static bool Valid(WorkspaceLayout? layout) => layout is not null
        && layout.Height is >= MinimumHeight and <= MaximumHeight
        && layout.Ratio is >= MinimumRatio and <= MaximumRatio
        && layout.ActiveGroup is 0 or 1 && ValidGroup(layout.Left, layout.LeftIndex) && ValidGroup(layout.Right, layout.RightIndex);

    /// <summary>Checks a group's size, selection and tabs.</summary>
    /// <param name="tabs">The group's tabs.</param>
    /// <param name="selected">The selected index.</param>
    /// <returns>Whether the group can be restored.</returns>
    private static bool ValidGroup(WorkspaceTab[]? tabs, int selected)
    {
        if (tabs is null || tabs.Length > MaximumTabs || selected < 0 || (tabs.Length == 0 ? selected != 0 : selected >= tabs.Length))
        {
            return false;
        }

        foreach (var tab in tabs)
        {
            if (!ValidTab(tab))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Rejects rooted and traversing paths on every supported platform.</summary>
    /// <param name="path">The project-relative path.</param>
    /// <returns>Whether the path has only safe relative components.</returns>
    private static bool ValidFile(string? path)
    {
        if (!ValidText(path, allowEmpty: false) || path![0] is '/' or '\\' || path.Contains(':'))
        {
            return false;
        }

        foreach (var range in path.AsSpan().SplitAny("/\\"))
        {
            var part = path.AsSpan()[range];
            if (part.IsEmpty || part[^1] is '.' or ' ')
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Rejects URLs that could persist credentials or private query data.</summary>
    /// <param name="address">The address.</param>
    /// <returns>Whether it is a safe HTTP address.</returns>
    private static bool ValidUrl(string? address)
    {
        if (!ValidText(address, allowEmpty: false) || address!.Contains('?') || address.Contains('#')
            || !Uri.TryCreate(address, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || uri.Host.Length == 0 || uri.UserInfo.Length > 0)
        {
            return false;
        }

        return HasSafeAuthority(address);
    }

    /// <summary>Checks for an explicit user information delimiter.</summary>
    /// <param name="address">The validated URL.</param>
    /// <returns>Whether the authority is free of user information.</returns>
    private static bool HasSafeAuthority(string address)
    {
        // A bare @ still denotes user info even if the username is empty.
        var start = address.IndexOf("://", StringComparison.Ordinal);
        if (start < 0)
        {
            return false;
        }

        var authority = address.AsSpan(start + "://".Length);
        var end = authority.IndexOf('/');
        return !(end >= 0 ? authority[..end] : authority).Contains('@');
    }

    /// <summary>Bounds stored text and rejects control characters.</summary>
    /// <param name="text">The value.</param>
    /// <param name="allowEmpty">Whether empty text is valid.</param>
    /// <returns>Whether the text can be stored.</returns>
    private static bool ValidText(string? text, bool allowEmpty)
    {
        if (text is null || text.Length > MaximumText || (!allowEmpty && string.IsNullOrWhiteSpace(text)))
        {
            return false;
        }

        foreach (var character in text)
        {
            if (char.IsControl(character))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Builds an opaque file name from the project identity.</summary>
    /// <param name="key">The project identity.</param>
    /// <returns>The local file name.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private string FilePath(string key) => Path.Combine(folder, $"workspace-{Secrets.Hash(key)}.json");
}
