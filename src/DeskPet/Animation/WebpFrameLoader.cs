using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;
using ImageMagick;
using BitmapSource = System.Windows.Media.Imaging.BitmapSource;

namespace DeskPet.Animation;

/// <summary>
/// Loads WebP images (static or animated) via Magick.NET, since WPF has no
/// native WebP decoder. Animated WebP frames are coalesced (composited over
/// the previous frame) so partial-frame deltas render correctly.
///
/// Requires NuGet: Magick.NET-Q8-AnyCPU
/// </summary>
public static class WebpFrameLoader
{
    /// <summary>Decode a WebP file into one or more composited BitmapSource frames.</summary>
    public static List<BitmapSource> LoadFrames(string webpPath)
    {
        var result = new List<BitmapSource>();
        using var collection = new MagickImageCollection(webpPath);

        // Coalesce composites animation deltas into full frames (in place).
        collection.Coalesce();
        foreach (var image in collection)
        {
            image.BackgroundColor = MagickColors.Transparent;
            // Round-trip each frame through PNG bytes → BitmapImage (ToBitmapSource
            // isn't available in Magick.NET v13 WPF surface).
            using var ms = new MemoryStream();
            image.Write(ms, MagickFormat.Png);
            ms.Position = 0;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            result.Add(bmp);
        }
        return result;
    }

    /// <summary>True if the file extension is a WebP.</summary>
    public static bool IsWebp(string path) =>
        Path.GetExtension(path).Equals(".webp", System.StringComparison.OrdinalIgnoreCase);
}

