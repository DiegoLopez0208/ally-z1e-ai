// OptiScaler Client - A frontend for managing OptiScaler installations
// Copyright (C) 2026 Agustín Montaña (Agustinm28)
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program. If not, see <https://www.gnu.org/licenses/>.

using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace OptiscalerClient.Helpers;

/// <summary>Reads what the interface needs to know about a game's art.</summary>
public static class ArtColors
{
    private const int Bins = 24;

    /// <summary>The art's most present vivid colour, always light enough for dark text on it; null if the art is grey.</summary>
    public static Color? Tint(Bitmap art) => Tint(Sample(art));

    internal static Color? Tint(Color[] pixels)
    {
        var (weight, x, y, saturation) = (new double[Bins], new double[Bins], new double[Bins], new double[Bins]);
        double opaque = 0;
        foreach (var pixel in pixels)
        {
            opaque += pixel.A / 255.0;
            var hsv = pixel.ToHsv();
            var w = hsv.S * hsv.S * hsv.V;
            var bin = (int)(hsv.H / 360 * Bins) % Bins;
            weight[bin] += w;
            x[bin] += w * Math.Cos(hsv.H * Math.PI / 180);
            y[bin] += w * Math.Sin(hsv.H * Math.PI / 180);
            saturation[bin] += w * hsv.S;
        }
        var best = Array.IndexOf(weight, System.Linq.Enumerable.Max(weight));
        if (weight[best] <= opaque * 0.03) return null;
        var hue = (Math.Atan2(y[best], x[best]) * 180 / Math.PI + 360) % 360;
        return new HslColor(1, hue, Math.Clamp(saturation[best] / weight[best], 0.5, 0.9), 0.72).ToRgb();
    }

    /// <summary>False for logos drawn in black, which vanish on a dark background.</summary>
    public static bool IsReadableOnDark(Bitmap logo)
    {
        double light = 0, opaque = 0;
        foreach (var pixel in Sample(logo))
        {
            // Premultiplied: transparent pixels weigh nothing in either sum.
            light += (0.3 * pixel.R + 0.59 * pixel.G + 0.11 * pixel.B) / 255;
            opaque += pixel.A / 255.0;
        }
        return opaque > 0 && light / opaque > 0.28;
    }

    /// <summary>The part of a logo that is drawn: many come with wide empty margins.</summary>
    public static PixelRect DrawnArea(Bitmap logo)
    {
        var (width, height) = (logo.PixelSize.Width, logo.PixelSize.Height);
        var bytes = Pixels(logo);
        var (left, top, right, bottom) = (width, height, -1, -1);
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                if (bytes[(y * width + x) * 4 + 3] > 16)
                    (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
        return right < 0 ? new PixelRect(logo.PixelSize) : new PixelRect(left, top, right - left + 1, bottom - top + 1);
    }

    private static byte[] Pixels(Bitmap bitmap)
    {
        var size = bitmap.PixelSize;
        var bytes = new byte[size.Width * size.Height * 4];
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try { bitmap.CopyPixels(new PixelRect(size), handle.AddrOfPinnedObject(), bytes.Length, size.Width * 4); }
        finally { handle.Free(); }
        return bytes;
    }

    private static Color[] Sample(Bitmap bitmap)
    {
        using var small = bitmap.CreateScaledBitmap(new PixelSize(32, 32), BitmapInterpolationMode.HighQuality);
        var bytes = Pixels(small);
        var red = small.Format == PixelFormats.Rgba8888 ? 0 : 2;
        var pixels = new Color[32 * 32];
        for (var i = 0; i < pixels.Length; i++)
            pixels[i] = new Color(bytes[i * 4 + 3], bytes[i * 4 + red], bytes[i * 4 + 1], bytes[i * 4 + 2 - red]);
        return pixels;
    }
}
