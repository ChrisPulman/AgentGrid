// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using AgentGrid.Core.Client;
using AgentGrid.Core.Contracts;
using Avalonia.Media.Imaging;

namespace AgentGrid.App.ViewModels;

/// <summary>Shows a file that goes with the next prompt.</summary>
internal sealed class AttachmentViewModel : IDisposable
{
    /// <summary>The height of the preview.</summary>
    private const int PreviewHeight = 72;

    /// <summary>The bytes of a kilobyte.</summary>
    private const double Kilobyte = 1024;

    /// <summary>Whether the file was made from the clipboard and is no longer needed afterwards.</summary>
    private readonly bool _isTemporary;

    /// <summary>Removes the file from the prompt.</summary>
    private readonly Action<AttachmentViewModel> _remove;

    /// <summary>Initializes a new instance of the <see cref="AttachmentViewModel"/> class.</summary>
    /// <param name="path">The file.</param>
    /// <param name="isTemporary">Whether the file was made from the clipboard.</param>
    /// <param name="remove">Removes the file from the prompt.</param>
    public AttachmentViewModel(string path, bool isTemporary, Action<AttachmentViewModel> remove)
    {
        FilePath = path;
        Size = new FileInfo(path).Length;
        MediaType = FindMediaType(Path.GetExtension(path));
        _isTemporary = isTemporary;
        _remove = remove;
        Preview = MediaType.StartsWith("image/", StringComparison.Ordinal) ? Load(path) : null;
    }

    /// <summary>Gets the file.</summary>
    public string FilePath { get; }

    /// <summary>Gets the name to show.</summary>
    public string Name => Path.GetFileName(FilePath);

    /// <summary>Gets the kind of content.</summary>
    public string MediaType { get; }

    /// <summary>Gets the size in bytes.</summary>
    public long Size { get; }

    /// <summary>Gets the size to show.</summary>
    public string SizeText => Size < Kilobyte * Kilobyte
        ? $"{Math.Ceiling(Size / Kilobyte).ToString("0", CultureInfo.CurrentCulture)} KB"
        : $"{(Size / Kilobyte / Kilobyte).ToString("0.0", CultureInfo.CurrentCulture)} MB";

    /// <summary>Gets the small picture of an image.</summary>
    public Bitmap? Preview { get; }

    /// <summary>Gets a value indicating whether there is a small picture.</summary>
    public bool HasPreview => Preview is not null;

    /// <inheritdoc/>
    public void Dispose()
    {
        Preview?.Dispose();
        if (_isTemporary)
        {
            File.Delete(FilePath);
        }
    }

    /// <summary>Removes the file from the prompt.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void Remove() => _remove(this);

    /// <summary>Sends the file to hosts. A host that already has it gets nothing.</summary>
    /// <param name="links">The hosts.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>What the prompt says about the file.</returns>
    internal async Task<Attachment> SendAsync(List<NodeLink> links, CancellationToken cancellationToken)
    {
        await using var content = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(content, cancellationToken));
        foreach (var link in links)
        {
            content.Position = 0;
            await HostCalls.UploadAsync(link, hash, content, cancellationToken);
        }

        return new(hash, Name, MediaType, Size);
    }

    /// <summary>Finds the kind of content. Agents look at these images themselves and open everything else as a file.</summary>
    /// <param name="extension">The end of the name.</param>
    /// <returns>The kind.</returns>
    private static string FindMediaType(string extension) => extension.ToUpperInvariant() switch
    {
        ".WAV" => "audio/wav",
        ".PNG" => "image/png",
        ".JPG" or ".JPEG" => "image/jpeg",
        ".GIF" => "image/gif",
        ".WEBP" => "image/webp",
        _ => "application/octet-stream",
    };

    /// <summary>Loads a small picture.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The picture, or <see langword="null"/> when the file is not one.</returns>
    private static Bitmap? Load(string path)
    {
        try
        {
            using var content = File.OpenRead(path);
            return Bitmap.DecodeToHeight(content, PreviewHeight);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or IOException)
        {
            System.Diagnostics.Trace.TraceWarning(exception.Message);
            return null;
        }
    }
}
