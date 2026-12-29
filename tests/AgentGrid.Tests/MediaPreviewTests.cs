// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using System.Net;
using System.Runtime.CompilerServices;
using AgentGrid.App.Services;

namespace AgentGrid.Tests;

/// <summary>Exercises immutable media snapshots through real bounded loopback HTTP requests.</summary>
internal sealed class MediaPreviewTests
{
    /// <summary>A recognisable WAV container prefix followed by deterministic sample bytes.</summary>
    private const string Wave = "RIFF0000WAVEabcdefghijkl";

    /// <summary>The largest permitted snapshot.</summary>
    private const int MaximumBytes = 16 * 1024 * 1024;

    /// <summary>The shared display path, which never needs to exist.</summary>
    private const string SamplePath = "sample.wav";

    /// <summary>The final byte of the four-byte sample range.</summary>
    private const int RangeLastByte = 3;

    /// <summary>The sample range length.</summary>
    private const int RangeLength = 4;

    /// <summary>The automatic expiry interval exercised over HTTP.</summary>
    private const int LifetimeMilliseconds = 100;

    /// <summary>The observation delay after automatic expiry.</summary>
    private const int ExpirationWaitMilliseconds = 500;

    /// <summary>The maximum HTTP request duration.</summary>
    private const int RequestSeconds = 3;

    /// <summary>Each allowed extension is served with an exact MIME type from memory.</summary>
    /// <param name="extension">The supported extension.</param>
    /// <param name="hex">The matching signature.</param>
    /// <param name="mime">The fixed MIME type.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments(".PDF", "255044462D312E370A", "application/pdf")]
    [Arguments(".mp4", "000000186674797069736F6D", "video/mp4")]
    [Arguments(".webm", "1A45DFA300", "video/webm")]
    [Arguments(".mp3", "494433040000", "audio/mpeg")]
    [Arguments(".mp3", "FFFB9000", "audio/mpeg")]
    [Arguments(".wav", "524946460000000057415645", "audio/wav")]
    [Arguments(".ogg", "4F67675300", "audio/ogg")]
    internal async Task ServesAllowedMediaWithoutOpeningThePath(string extension, string hex, string mime)
    {
        var bytes = Convert.FromHexString(hex);
        using var preview = MediaPreview.Start($"nonexistent-folder/never-read{extension}", bytes);
        using var client = CreateClient();
        using var response = await client.GetAsync(preview.Address);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(response.Content.Headers.ContentType?.MediaType).IsEqualTo(mime);
        await Assert.That(Convert.ToHexString(await response.Content.ReadAsByteArrayAsync())).IsEqualTo(hex);
        await Assert.That(preview.Address.Host).IsEqualTo("127.0.0.1");
        await Assert.That(preview.Address.AbsolutePath.Contains("never-read", StringComparison.Ordinal)).IsFalse();
    }

    /// <summary>Caller mutation cannot change the private snapshot, and every opening has a unique route.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task CopiesSnapshotsAndUsesDistinctRoutes()
    {
        var bytes = WaveBytes();
        using var first = MediaPreview.Start(SamplePath, bytes);
        using var second = MediaPreview.Start(SamplePath, bytes);
        Array.Clear(bytes);
        using var client = CreateClient();
        await Assert.That(await client.GetStringAsync(first.Address)).IsEqualTo(Wave);
        await Assert.That(first.Address.AbsolutePath == second.Address.AbsolutePath).IsFalse();
        using var otherRoute = await client.GetAsync(new Uri(first.Address, second.Address.AbsolutePath));
        await Assert.That(otherRoute.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
    }

    /// <summary>No document scripts, plugins, caches, frames or CORS permissions are enabled.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task UsesRestrictiveHeadersAndNativeInlineContent()
    {
        using var preview = MediaPreview.Start("file.pdf", "%PDF-1.7\n"u8.ToArray());
        using var client = CreateClient();
        using var response = await client.GetAsync(preview.Address);
        await Assert.That(First(response.Headers.GetValues("X-Content-Type-Options"))).IsEqualTo("nosniff");
        await Assert.That(First(response.Headers.GetValues("Referrer-Policy"))).IsEqualTo("no-referrer");
        await Assert.That(First(response.Headers.GetValues("Cross-Origin-Resource-Policy"))).IsEqualTo("same-origin");
        await Assert.That(First(response.Headers.GetValues("X-Frame-Options"))).IsEqualTo("DENY");
        await Assert.That(response.Headers.CacheControl?.NoStore).IsTrue();
        await Assert.That(response.Content.Headers.ContentDisposition?.DispositionType).IsEqualTo("inline");
        await Assert.That(response.Headers.Contains("Access-Control-Allow-Origin")).IsFalse();
        var policy = First(response.Headers.GetValues("Content-Security-Policy"));
        await Assert.That(policy.Contains("script-src 'none'", StringComparison.Ordinal)).IsTrue();
        await Assert.That(policy.Contains("object-src 'none'", StringComparison.Ordinal)).IsTrue();
        await Assert.That(policy.Contains("sandbox", StringComparison.Ordinal)).IsTrue();
    }

    /// <summary>Playback clients can seek using one explicit, open-ended or suffix range.</summary>
    /// <param name="range">The requested range.</param>
    /// <param name="expected">The returned sample bytes.</param>
    /// <param name="contentRange">The exact inclusive response range.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("bytes=0-3", "RIFF", "bytes 0-3/24")]
    [Arguments("bytes=20-", "ijkl", "bytes 20-23/24")]
    [Arguments("bytes=-4", "ijkl", "bytes 20-23/24")]
    [Arguments("bytes=20-999", "ijkl", "bytes 20-23/24")]
    [Arguments("bytes=-999", Wave, "bytes 0-23/24")]
    internal async Task SupportsSingleByteRanges(string range, string expected, string contentRange)
    {
        using var preview = MediaPreview.Start(SamplePath, WaveBytes());
        using var client = CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, preview.Address);
        _ = request.Headers.TryAddWithoutValidation(nameof(HttpRequestHeader.Range), range);
        using var response = await client.SendAsync(request);
        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.PartialContent);
        await Assert.That(response.Content.Headers.ContentRange?.ToString()).IsEqualTo(contentRange);
        await Assert.That(await response.Content.ReadAsStringAsync()).IsEqualTo(expected);
        await Assert.That(First(response.Headers.AcceptRanges)).IsEqualTo("bytes");
    }

    /// <summary>Malformed, multipart, overflowing and unsatisfiable ranges never return media bytes.</summary>
    /// <param name="range">The rejected range.</param>
    /// <returns>The test.</returns>
    [Test]
    [Arguments("bytes=24-")]
    [Arguments("bytes=5-2")]
    [Arguments("bytes=-0")]
    [Arguments("bytes=0-1,4-5")]
    [Arguments("bytes=9223372036854775808-")]
    [Arguments("bytes=+1-2")]
    [Arguments("bytes=1--2")]
    [Arguments("items=0-1")]
    [Arguments("bytes=-")]
    internal async Task RejectsUnsafeRanges(string range)
    {
        using var preview = MediaPreview.Start(SamplePath, WaveBytes());
        using var client = CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, preview.Address);
        _ = request.Headers.TryAddWithoutValidation(nameof(HttpRequestHeader.Range), range);
        using var response = await client.SendAsync(request);
        if (OperatingSystem.IsWindows() && range is "bytes=1--2" or "bytes=-" or "bytes=+1-2")
        {
            // HTTP.sys rejects malformed syntax before HttpListener can issue a range response.
            await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.BadRequest);
            await Assert.That((await response.Content.ReadAsStringAsync()).Contains(Wave, StringComparison.Ordinal)).IsFalse();
            return;
        }

        await Assert.That(response.StatusCode).IsEqualTo(HttpStatusCode.RequestedRangeNotSatisfiable);
        await Assert.That(response.Content.Headers.ContentRange?.ToString()).IsEqualTo("bytes */24");
        await Assert.That((await response.Content.ReadAsByteArrayAsync()).Length).IsEqualTo(0);
    }

    /// <summary>HEAD returns metadata without a body, and an unvalidated If-Range gets the complete snapshot.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task SupportsHeadAndDoesNotHonorUnvalidatedIfRange()
    {
        using var preview = MediaPreview.Start(SamplePath, WaveBytes());
        using var client = CreateClient();
        using var head = new HttpRequestMessage(HttpMethod.Head, preview.Address);
        head.Headers.Range = new(0, RangeLastByte);
        using var metadata = await client.SendAsync(head);
        await Assert.That(metadata.StatusCode).IsEqualTo(HttpStatusCode.PartialContent);
        await Assert.That(metadata.Content.Headers.ContentLength).IsEqualTo(RangeLength);
        await Assert.That((await metadata.Content.ReadAsByteArrayAsync()).Length).IsEqualTo(0);
        using var conditional = new HttpRequestMessage(HttpMethod.Get, preview.Address);
        conditional.Headers.Range = new(0, RangeLastByte);
        _ = conditional.Headers.TryAddWithoutValidation("If-Range", "\"unvalidated\"");
        using var complete = await client.SendAsync(conditional);
        await Assert.That(complete.StatusCode).IsEqualTo(HttpStatusCode.OK);
        await Assert.That(await complete.Content.ReadAsStringAsync()).IsEqualTo(Wave);
    }

    /// <summary>Extra paths, query strings, methods, origins and alternate Host values cannot access the snapshot.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsUnscopedRequests()
    {
        using var preview = MediaPreview.Start(SamplePath, WaveBytes());
        using var client = CreateClient();
        foreach (var address in new[] { new Uri(preview.Address, "/"), new Uri(preview.Address, "/etc/passwd"), new Uri($"{preview.Address}?file=secret") })
        {
            using var missing = await client.GetAsync(address);
            await Assert.That(missing.StatusCode).IsEqualTo(HttpStatusCode.NotFound);
        }

        using var post = new HttpRequestMessage(HttpMethod.Post, preview.Address) { Content = new StringContent("unsupported") };
        using var wrongMethod = await client.SendAsync(post);
        await Assert.That(wrongMethod.StatusCode).IsEqualTo(HttpStatusCode.MethodNotAllowed);
        await Assert.That(wrongMethod.Headers.ConnectionClose).IsTrue();
        await Assert.That(wrongMethod.Content.Headers.ContentLength).IsEqualTo(0L);
        using var origin = new HttpRequestMessage(HttpMethod.Get, preview.Address);
        _ = origin.Headers.TryAddWithoutValidation("Origin", "https://foreign.example");
        using var forbidden = await client.SendAsync(origin);
        await Assert.That(forbidden.StatusCode).IsEqualTo(HttpStatusCode.Forbidden);
        await Assert.That(forbidden.Headers.ConnectionClose).IsTrue();
        await Assert.That(forbidden.Content.Headers.ContentLength).IsEqualTo(0L);
        using var host = new HttpRequestMessage(HttpMethod.Get, preview.Address);
        host.Headers.Host = $"localhost:{preview.Address.Port}";
        using var rebound = await client.SendAsync(host);
        await Assert.That(rebound.IsSuccessStatusCode).IsFalse();
    }

    /// <summary>Revocation immediately closes the listener when its owner leaves the scope.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task DisposalRevokesTheAddress()
    {
        using var client = CreateClient();
        Uri address;
        using (var preview = MediaPreview.Start(SamplePath, WaveBytes()))
        {
            address = preview.Address;
            using var before = await client.GetAsync(address);
            await Assert.That(before.IsSuccessStatusCode).IsTrue();
        }

        await Assert.That(async () => await client.GetAsync(address)).Throws<HttpRequestException>();
    }

    /// <summary>The expiration timer revokes even a preview whose owner remains alive.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task AutomaticallyExpiresTheListener()
    {
        var lifetime = TimeSpan.FromMilliseconds(LifetimeMilliseconds);
        using var preview = MediaPreview.Start(SamplePath, WaveBytes(), lifetime);
        using var client = CreateClient();
        await Task.Delay(TimeSpan.FromMilliseconds(ExpirationWaitMilliseconds));
        await Assert.That(async () => await client.GetAsync(preview.Address)).Throws<HttpRequestException>();
    }

    /// <summary>Unsafe formats, mismatched signatures and oversized payloads are refused before binding.</summary>
    /// <returns>The test.</returns>
    [Test]
    internal async Task RejectsUnsupportedAndMismatchedSnapshots()
    {
        var wave = WaveBytes();
        await Assert.That(() => MediaPreview.Start("active.html", wave)).Throws<ArgumentException>();
        await Assert.That(() => MediaPreview.Start("fake.pdf", wave)).Throws<ArgumentException>();
        await Assert.That(static () => MediaPreview.Start("fake.mp3", "<script>"u8.ToArray())).Throws<ArgumentException>();
        await Assert.That(static () => MediaPreview.Start("empty.wav", [])).Throws<ArgumentException>();
        await Assert.That(static () => MediaPreview.Start("huge.wav", new byte[MaximumBytes + 1])).Throws<ArgumentException>();
        await Assert.That(() => MediaPreview.Start(SamplePath, wave, TimeSpan.Zero)).Throws<ArgumentException>();
        await Assert.That(() => MediaPreview.Start(SamplePath, wave, TimeSpan.FromHours(1))).Throws<ArgumentException>();
    }

    /// <summary>Creates a short-lived direct loopback client without system proxy routing.</summary>
    /// <returns>The caller-owned transport.</returns>
    private static HttpClient CreateClient() => new(new HttpClientHandler { UseProxy = false, CheckCertificateRevocationList = true }) { Timeout = TimeSpan.FromSeconds(RequestSeconds) };

    /// <summary>Creates a fresh owned sample without runtime text encoding.</summary>
    /// <returns>The writable test snapshot.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte[] WaveBytes() => "RIFF0000WAVEabcdefghijkl"u8.ToArray();

    /// <summary>Reads one response header value without allocating a LINQ iterator.</summary>
    /// <param name="values">The HTTP header values.</param>
    /// <returns>The first header value, or an empty string.</returns>
    private static string First(IEnumerable<string> values)
    {
        using var enumerator = values.GetEnumerator();
        return enumerator.MoveNext() ? enumerator.Current : string.Empty;
    }
}
