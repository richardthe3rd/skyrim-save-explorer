using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace EssExplorer.App.Services;

internal static class Screenshots
{
    /// <summary>
    /// The save's screenshot as a bitmap: the header stores it as RGBA rows (alpha is 255 in every
    /// save seen so far; it is drawn opaque regardless). Null when the size does not match.
    /// </summary>
    public static Bitmap? ToBitmap(IReadOnlyList<byte> rgba, uint width, uint height)
    {
        if (width is 0 or > 4096 || height is 0 or > 4096 || rgba.Count != (long)width * height * 4)
        {
            return null;
        }

        var pixels = rgba as byte[] ?? [.. rgba];
        var bitmap = new WriteableBitmap(
            new PixelSize((int)width, (int)height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
        using (var fb = bitmap.Lock())
        {
            for (var y = 0; y < (int)height; y++)
            {
                Marshal.Copy(pixels, y * (int)width * 4, fb.Address + (y * fb.RowBytes), (int)width * 4);
            }
        }

        return bitmap;
    }
}
