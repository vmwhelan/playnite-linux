using Playnite.SDK;
using System;
using System.IO;

namespace Playnite.Common
{
    /// <summary>
    /// Linux port: the format-conversion part of upstream's WPF Images class.
    /// Avalonia (Skia) reads png, jpg, webp, gif, bmp and ico directly.
    /// </summary>
    public static class Images
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        public static string ConvertToCompatibleFormat(string imagePath, string outFileRoot)
        {
            if (imagePath.IsNullOrEmpty() || !File.Exists(imagePath))
            {
                return null;
            }

            var ext = Path.GetExtension(imagePath).ToLowerInvariant();
            if (ext == ".exe" || ext == ".tga")
            {
                // TODO(linux): extract .exe icons (e.g. via icoutils' wrestool) and convert TGA.
                logger.Warn($"Image format {ext} isn't supported yet on Linux: {imagePath}");
                return null;
            }

            return imagePath;
        }
    }
}
