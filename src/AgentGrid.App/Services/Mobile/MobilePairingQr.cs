// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia.Media.Imaging;
using QRCoder;
using SkiaSharp;
using ZXing;

namespace AgentGrid.App.Services.Mobile;

/// <summary>Renders a pairing ticket entirely in memory on the Master.</summary>
internal static class MobilePairingQr
{
    /// <summary>Creates a black and white QR image with the standard quiet zone.</summary>
    /// <param name="ticket">The current one-use pairing ticket.</param>
    /// <returns>The image owned by the pairing editor.</returns>
    internal static Bitmap? Create(string ticket)
    {
        // Some payloads produce a pattern that a camera decoder mistakes for a finder.
        // Re-encode the same one-time ticket, without changing its expiry or permissions.
        return Render(ticket, QRCodeGenerator.ECCLevel.M)
            ?? Render(ticket, QRCodeGenerator.ECCLevel.Q)
            ?? Render(ticket, QRCodeGenerator.ECCLevel.H);
    }

    /// <summary>Returns an image only when the mobile decoder reads the exact ticket.</summary>
    /// <param name="ticket">The current ticket.</param>
    /// <param name="level">QR error correction strength.</param>
    /// <returns>A verified image, or null if this pattern could not be scanned.</returns>
    private static Bitmap? Render(string ticket, QRCodeGenerator.ECCLevel level)
    {
        const int moduleSize = 3;
        using var data = QRCodeGenerator.GenerateQrCode(ticket, level);
        using var code = new PngByteQRCode(data);
        var bytes = code.GetGraphic(moduleSize);
        try
        {
            using var original = SKBitmap.Decode(bytes);
            using var image = original.Copy(SKColorType.Bgra8888);
            if (!Matches(image, ticket))
            {
                return null;
            }

            using var stream = new MemoryStream(bytes, writable: false);
            return new(stream);
        }
        finally
        {
            Array.Clear(bytes);
        }
    }

    /// <summary>Checks the rendered pixels locally without recording or transferring the ticket.</summary>
    /// <param name="image">The rendered QR image.</param>
    /// <param name="ticket">The expected text.</param>
    /// <returns>Whether scanning succeeds.</returns>
    private static bool Matches(SKBitmap image, string ticket)
    {
        var pixels = image.Bytes;
        try
        {
            const RGBLuminanceSource.BitmapFormat format = RGBLuminanceSource.BitmapFormat.BGRA32;
            var reader = new BarcodeReaderGeneric { Options = new() { PossibleFormats = [BarcodeFormat.QR_CODE], TryHarder = true } };
            return reader.Decode(new RGBLuminanceSource(pixels, image.Width, image.Height, format))?.Text == ticket;
        }
        finally
        {
            Array.Clear(pixels);
        }
    }
}
