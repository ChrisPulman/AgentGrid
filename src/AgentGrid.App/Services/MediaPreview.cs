// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;

namespace AgentGrid.App.Services;

/// <summary>Serves one immutable media snapshot to a native browser over an expiring loopback URL.</summary>
internal sealed class MediaPreview : IDisposable
{
    /// <summary>The largest accepted snapshot.</summary>
    private const int MaximumBytes = 16 * 1024 * 1024;

    /// <summary>The number of ephemeral port reservations to attempt.</summary>
    private const int BindAttempts = 8;

    /// <summary>The number of random bytes in the unguessable route.</summary>
    private const int RouteBytes = 32;

    /// <summary>The width and offset of the first MP4 box identifier.</summary>
    private const int SignatureWidth = 4;

    /// <summary>The offset of the WAV format identifier.</summary>
    private const int WaveFormatOffset = 8;

    /// <summary>The minimum length of a container header.</summary>
    private const int ContainerHeaderLength = 12;

    /// <summary>The WebM EBML container signature.</summary>
    private static readonly byte[] _webmSignature = [0x1A, 0x45, 0xDF, 0xA3];

    /// <summary>The maximum time an individual response may spend writing.</summary>
    private static readonly TimeSpan _writeTimeout = TimeSpan.FromSeconds(5);

    /// <summary>The default lifetime of an opened preview.</summary>
    private static readonly TimeSpan _lifetime = TimeSpan.FromMinutes(15);

    /// <summary>The exact loopback listener owned by this preview.</summary>
    private readonly HttpListener _listener;

    /// <summary>The response MIME type chosen from extension and signature.</summary>
    private readonly string _contentType;

    /// <summary>The exact host and port accepted in the Host header.</summary>
    private readonly string _authority;

    /// <summary>The expiration deadline, also checked before every request.</summary>
    private readonly DateTimeOffset _expires;

    /// <summary>Stops requests and releases the listener after the bounded lifetime.</summary>
    private readonly ITimer _expiry;

    /// <summary>The caller-supplied clock for expiration and response deadlines.</summary>
    private readonly TimeProvider _clock;

    /// <summary>The privately copied snapshot, released when the preview closes.</summary>
    private byte[] _bytes;

    /// <summary>Ensures concurrent timer and owner disposal remain idempotent.</summary>
    private int _disposed;

    /// <summary>Initializes a new instance of the <see cref="MediaPreview"/> class.</summary>
    /// <param name="listener">The already bound loopback listener.</param>
    /// <param name="address">The unique snapshot URL.</param>
    /// <param name="bytes">The owned snapshot.</param>
    /// <param name="contentType">The validated MIME type.</param>
    /// <param name="lifetime">The maximum listener lifetime.</param>
    /// <param name="clock">The caller-supplied clock.</param>
    private MediaPreview(HttpListener listener, Uri address, byte[] bytes, string contentType, TimeSpan lifetime, TimeProvider clock)
    {
        _listener = listener;
        Address = address;
        _authority = address.Authority;
        _bytes = bytes;
        _contentType = contentType;
        _clock = clock;
        _expires = _clock.GetUtcNow() + lifetime;
        _expiry = _clock.CreateTimer(_ => Dispose(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _ = _expiry.Change(lifetime, Timeout.InfiniteTimeSpan);
        _ = RunAsync();
    }

    /// <summary>Gets the expiring, unguessable URL of this snapshot.</summary>
    internal Uri Address { get; }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _expiry.Dispose();
        _listener.Close();
        _bytes = [];
    }

    /// <summary>Copies and serves supported media without opening the supplied filesystem path.</summary>
    /// <param name="path">A display path used only to select the media extension.</param>
    /// <param name="bytes">The previously authorized file snapshot.</param>
    /// <returns>The owned preview, which the caller must dispose.</returns>
    /// <exception cref="ArgumentException">The media type, bytes or lifetime is invalid.</exception>
    /// <exception cref="HttpListenerException">No loopback listener can be reserved.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static MediaPreview Start(string path, byte[] bytes) => Start(path, bytes, _lifetime, TimeProvider.System);

    /// <summary>Starts a preview with a bounded lifetime, also allowing short expiration tests.</summary>
    /// <param name="path">The display path; no file is opened.</param>
    /// <param name="bytes">The authorized bytes to copy.</param>
    /// <param name="lifetime">A positive lifetime of at most fifteen minutes.</param>
    /// <param name="timeProvider">The clock used for expiration, or the system clock.</param>
    /// <returns>The owned preview.</returns>
    /// <exception cref="ArgumentException">The media type, bytes or lifetime is invalid.</exception>
    /// <exception cref="HttpListenerException">No loopback listener can be reserved.</exception>
    internal static MediaPreview Start(string path, byte[] bytes, TimeSpan lifetime, TimeProvider? timeProvider = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length is 0 or > MaximumBytes || lifetime <= TimeSpan.Zero || lifetime > _lifetime)
        {
            throw new ArgumentException("Use a nonempty media snapshot of at most 16 MiB and a lifetime of at most fifteen minutes.");
        }

        var snapshot = (byte[])bytes.Clone();
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var contentType = ContentType(extension, snapshot);
        var route = $"/{Convert.ToHexString(RandomNumberGenerator.GetBytes(RouteBytes))}/preview{extension}";
        var attempt = 0;
        while (true)
        {
            using var reservation = new TcpListener(IPAddress.Loopback, 0);
            reservation.Start();
            var port = ((IPEndPoint)reservation.LocalEndpoint).Port;
            reservation.Stop();
            var origin = $"http://127.0.0.1:{port}";
            var listener = new HttpListener();
            listener.Prefixes.Add($"{origin}/");
            try
            {
                listener.Start();
                return new(listener, new Uri($"{origin}{route}"), snapshot, contentType, lifetime, timeProvider ?? TimeProvider.System);
            }
            catch (HttpListenerException) when (attempt < BindAttempts - 1)
            {
                listener.Close();
                attempt++;
            }
            catch
            {
                listener.Close();
                throw;
            }
        }
    }

    /// <summary>Requires the signature of the declared passive browser media type.</summary>
    /// <param name="extension">The lower-case extension.</param>
    /// <param name="bytes">The owned media snapshot.</param>
    /// <returns>The fixed browser MIME type.</returns>
    /// <exception cref="ArgumentException">The extension is unsupported or the signature does not match.</exception>
    private static string ContentType(string extension, ReadOnlySpan<byte> bytes) => extension switch
    {
        ".pdf" when bytes.StartsWith("%PDF-"u8) => "application/pdf",
        ".mp4" when bytes.Length >= ContainerHeaderLength && bytes.Slice(SignatureWidth, SignatureWidth).SequenceEqual("ftyp"u8) => "video/mp4",
        ".webm" when bytes.StartsWith(_webmSignature) => "video/webm",
        ".mp3" when bytes.StartsWith("ID3"u8) || IsMpegAudio(bytes) => "audio/mpeg",
        ".wav" when IsWave(bytes) => "audio/wav",
        ".ogg" when bytes.StartsWith("OggS"u8) => "audio/ogg",
        _ => throw new ArgumentException("The snapshot must match a supported PDF, MP4, WebM, MP3, WAV or Ogg media signature."),
    };

    /// <summary>Checks the fixed identifiers of a WAV container.</summary>
    /// <param name="bytes">The media snapshot.</param>
    /// <returns>Whether the WAV header is present.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsWave(ReadOnlySpan<byte> bytes) => bytes.Length >= ContainerHeaderLength
        && bytes.StartsWith("RIFF"u8) && bytes.Slice(WaveFormatOffset, SignatureWidth).SequenceEqual("WAVE"u8);

    /// <summary>Checks MPEG sync, version, layer, bitrate and sample-rate header bits.</summary>
    /// <param name="bytes">The media snapshot.</param>
    /// <returns>Whether a valid MPEG audio frame prefix is present.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsMpegAudio(ReadOnlySpan<byte> bytes) => bytes.Length >= 3
        && bytes[0] == 0xFF && (bytes[1] & 0xE0) == 0xE0
        && (bytes[1] & 0x18) != 0x08 && (bytes[1] & 0x06) != 0
        && (bytes[2] & 0xF0) is not 0 and not 0xF0 && (bytes[2] & 0x0C) != 0x0C;

    /// <summary>Parses a single bounded byte range, rejecting multipart or malformed requests.</summary>
    /// <param name="range">The Range header.</param>
    /// <param name="length">The snapshot length.</param>
    /// <param name="start">The inclusive start.</param>
    /// <param name="end">The inclusive end.</param>
    /// <returns>Whether one satisfiable range was supplied.</returns>
    private static bool TryRange(string range, int length, out int start, out int end)
    {
        start = 0;
        end = length - 1;
        if (length == 0 || !range.StartsWith("bytes=", StringComparison.Ordinal))
        {
            return false;
        }

        var limits = range.AsSpan("bytes=".Length);
        var dash = limits.IndexOf('-');
        if (dash < 0)
        {
            return false;
        }

        var left = limits[..dash];
        var right = limits[(dash + 1)..];
        return left.IsEmpty ? TrySuffix(right, length, out start) : TryExplicitRange(left, right, length, out start, out end);
    }

    /// <summary>Parses a suffix range while preserving the inclusive final byte.</summary>
    /// <param name="right">The requested suffix length.</param>
    /// <param name="length">The snapshot length.</param>
    /// <param name="start">The inclusive first byte.</param>
    /// <returns>Whether the suffix is positive and representable.</returns>
    private static bool TrySuffix(ReadOnlySpan<char> right, int length, out int start)
    {
        start = 0;
        if (!long.TryParse(right, NumberStyles.None, CultureInfo.InvariantCulture, out var suffix) || suffix <= 0)
        {
            return false;
        }

        start = (int)Math.Max(0, length - suffix);
        return true;
    }

    /// <summary>Parses an explicit or open-ended byte range.</summary>
    /// <param name="left">The first byte.</param>
    /// <param name="right">The optional last byte.</param>
    /// <param name="length">The snapshot length.</param>
    /// <param name="start">The inclusive first byte.</param>
    /// <param name="end">The inclusive last byte.</param>
    /// <returns>Whether the bounds are ordered and satisfiable.</returns>
    private static bool TryExplicitRange(ReadOnlySpan<char> left, ReadOnlySpan<char> right, int length, out int start, out int end)
    {
        start = 0;
        end = length - 1;
        if (!long.TryParse(left, NumberStyles.None, CultureInfo.InvariantCulture, out var first) || first >= length)
        {
            return false;
        }

        start = (int)first;
        if (right.IsEmpty)
        {
            return true;
        }

        if (!long.TryParse(right, NumberStyles.None, CultureInfo.InvariantCulture, out var last) || last < first)
        {
            return false;
        }

        end = (int)Math.Min(last, length - 1);
        return true;
    }

    /// <summary>Sets headers shared by successful and rejected preview responses.</summary>
    /// <param name="response">The browser response.</param>
    /// <param name="playback">Allow the native player to read this origin only.</param>
    private static void SetSecurityHeaders(HttpListenerResponse response, bool playback)
    {
        response.ContentLength64 = 0;
        response.Headers["Cache-Control"] = "no-store, max-age=0";
        response.Headers["Pragma"] = "no-cache";
        response.Headers["X-Content-Type-Options"] = "nosniff";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
        response.Headers["X-Frame-Options"] = "DENY";
        response.Headers["Content-Security-Policy"] = "default-src 'none'; script-src 'none'; object-src 'none'; "
            + "base-uri 'none'; form-action 'none'; frame-ancestors 'none'; "
            + (playback ? "media-src 'self'; sandbox allow-same-origin" : "sandbox");
    }

    /// <summary>Chooses the reviewed range and prepares its response metadata.</summary>
    /// <param name="request">The exact scoped request.</param>
    /// <param name="response">The browser response.</param>
    /// <param name="length">The immutable snapshot length.</param>
    /// <param name="start">The inclusive first byte.</param>
    /// <param name="end">The inclusive final byte.</param>
    /// <returns>Whether there is a satisfiable response.</returns>
    private static bool SetRange(HttpListenerRequest request, HttpListenerResponse response, int length, out int start, out int end)
    {
        start = 0;
        end = length - 1;
        var range = request.Headers[nameof(HttpRequestHeader.Range)];
        if (range is null || request.Headers["If-Range"] is not null)
        {
            return true;
        }

        if (!TryRange(range, length, out start, out end))
        {
            response.StatusCode = (int)HttpStatusCode.RequestedRangeNotSatisfiable;
            response.Headers["Content-Range"] = $"bytes */{length}";
            return false;
        }

        response.StatusCode = (int)HttpStatusCode.PartialContent;
        response.Headers["Content-Range"] = $"bytes {start}-{end}/{length}";
        return true;
    }

    /// <summary>Accepts requests until the owner closes the preview or its lifetime expires.</summary>
    /// <returns>The bounded listener loop.</returns>
    private async Task RunAsync()
    {
        while (Volatile.Read(ref _disposed) == 0)
        {
            try
            {
                var context = await _listener.GetContextAsync().ConfigureAwait(false);
                await ServeAsync(context).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException or IOException or OperationCanceledException)
            {
                // Closing the listener aborts pending accepts and disconnected browser reads.
            }
        }
    }

    /// <summary>Checks the exact loopback identity and absence of a foreign browser origin.</summary>
    /// <param name="request">The browser request.</param>
    /// <returns>Whether the request belongs to this listener.</returns>
    private bool IsSafeRequest(HttpListenerRequest request)
    {
        var origin = request.Headers["Origin"];
        return request.RemoteEndPoint is { } remote && IPAddress.IsLoopback(remote.Address)
            && request.Headers["Host"] == _authority
            && (origin is null || origin == Address.GetLeftPart(UriPartial.Authority));
    }

    /// <summary>Validates method, route, request identity and preview lifetime.</summary>
    /// <param name="request">The browser request.</param>
    /// <param name="response">Receives a rejection status when required.</param>
    /// <returns>Whether the snapshot may be served.</returns>
    private bool Authorizes(HttpListenerRequest request, HttpListenerResponse response)
    {
        if (Volatile.Read(ref _disposed) != 0 || _clock.GetUtcNow() >= _expires)
        {
            response.StatusCode = (int)HttpStatusCode.Gone;
            return false;
        }

        if (!IsSafeRequest(request))
        {
            response.StatusCode = (int)HttpStatusCode.Forbidden;
            return false;
        }

        if (request.RawUrl != Address.AbsolutePath)
        {
            response.StatusCode = (int)HttpStatusCode.NotFound;
            return false;
        }

        if (request.HttpMethod is "GET" or "HEAD")
        {
            return true;
        }

        response.StatusCode = (int)HttpStatusCode.MethodNotAllowed;
        response.Headers["Allow"] = "GET, HEAD";
        return false;
    }

    /// <summary>Serves only the exact snapshot route with no active content or cross-origin permissions.</summary>
    /// <param name="context">The accepted loopback request.</param>
    /// <returns>The response write.</returns>
    private async Task ServeAsync(HttpListenerContext context)
    {
        using var response = context.Response;
        var request = context.Request;
        SetSecurityHeaders(response, _contentType != "application/pdf");
        if (!Authorizes(request, response))
        {
            // A rejected method may leave an unread request body. Do not reuse its connection.
            response.KeepAlive = false;
            return;
        }

        var bytes = _bytes;
        response.ContentType = _contentType;
        response.Headers["Content-Disposition"] = "inline";
        response.Headers["Accept-Ranges"] = "bytes";
        if (!SetRange(request, response, bytes.Length, out var start, out var end))
        {
            return;
        }

        response.ContentLength64 = end - start + 1;
        if (request.HttpMethod != "GET" || response.ContentLength64 <= 0)
        {
            return;
        }

        using var deadline = new CancellationTokenSource(_writeTimeout, _clock);
        await response.OutputStream.WriteAsync(bytes.AsMemory(start, end - start + 1), deadline.Token).ConfigureAwait(false);
    }
}
