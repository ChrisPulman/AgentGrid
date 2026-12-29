// Copyright (c) 2019-2026 Chris Pulman and contributors. All rights reserved.
// Chris Pulman and contributors licenses this file to you under the MIT license.
// See the LICENSE file in the project root for full license information.

using Avalonia.Media.Imaging;
using QRCoder;

namespace AgentGrid.App.Services.Mobile;

/// <summary>Renders a pairing ticket entirely in memory on the Master.</summary>
internal static class MobilePairingQr
{
    /// <summary>Creates a black and white QR image with the standard quiet zone.</summary>
    /// <param name="ticket">The current one-use pairing ticket.</param>
    /// <returns>The image owned by the pairing editor.</returns>
    internal static Bitmap Create(string ticket)
    {
        // Fit whole modules in the pairing panel without fractional resampling at 100% scale.
        const int moduleSize = 3;
        using var data = QRCodeGenerator.GenerateQrCode(ticket, QRCodeGenerator.ECCLevel.M);
        using var code = new PngByteQRCode(data);
        var bytes = code.GetGraphic(moduleSize);
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            return new(stream);
        }
        finally
        {
            Array.Clear(bytes);
        }
    }
}
