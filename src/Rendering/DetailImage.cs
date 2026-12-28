using System;
using System.IO;
using System.Threading;
using System.Windows.Media.Imaging;

namespace CodexMarkdownReader.Rendering
{
    // A short-lived, optional decode for the image viewer only. The preview LRU
    // keeps its smaller image. The image source is dropped on navigation or close.
    internal static class DetailImage
    {
        internal const int MaxSide = 12000;
        internal const long MaxPixels = 24L * 1000 * 1000;
        internal const long MaxDecodedBytes = 128L * 1024 * 1024;
        private static int decoding;

        internal static bool WithinBudget(int width, int height, int depth)
        {
            if (width <= 0 || height <= 0 || width > MaxSide || height > MaxSide || depth <= 0 || depth > 128) return false;
            long pixels = (long)width * height;
            return pixels <= MaxPixels && pixels * Math.Max(4, (depth + 7) / 8) <= MaxDecodedBytes;
        }

        internal static BitmapSource Load(DocumentImage entry)
        {
            if (entry == null || !LinkPolicy.IsImagePath(entry.Path) || entry.Length <= 0 ||
                entry.Length > ImageCache.MaxFileBytes || !entry.Current()) throw new IOException("图片已变更或超出文件上限");
            if (Interlocked.CompareExchange(ref decoding, 1, 0) != 0) throw new IOException("还有图片正在解码，请稍后重试");
            try
            {
                using (var file = new FileStream(entry.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (file.Length != entry.Length || !entry.Current()) throw new IOException("图片已变更，请重新打开");
                    var decoder = BitmapDecoder.Create(file, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                    var first = decoder.Frames[0];
                    if (!WithinBudget(first.PixelWidth, first.PixelHeight, first.Format.BitsPerPixel))
                        throw new IOException("超出原像素解码上限，保留缩略图");
                    int orientation = ExportImage.Orientation(decoder, first);
                    file.Position = 0;
                    var original = new BitmapImage();
                    original.BeginInit();
                    original.CacheOption = BitmapCacheOption.OnLoad;
                    original.StreamSource = file;
                    original.EndInit();
                    if (original.PixelWidth != first.PixelWidth || original.PixelHeight != first.PixelHeight ||
                        !WithinBudget(original.PixelWidth, original.PixelHeight, original.Format.BitsPerPixel))
                        throw new IOException("解码尺寸异常，保留缩略图");
                    var full = ExportImage.Orient(original, orientation);
                    full.Freeze();
                    return full;
                }
            }
            finally { Interlocked.Exchange(ref decoding, 0); }
        }

        // Anchor the pixel below the pointer, accounting for a centered image that
        // used to be smaller than the viewport. Clamp at both edges after zooming.
        internal static double ZoomOffset(double oldOrigin, double oldSize, double newSize, double pointer, double viewport)
        {
            if (oldSize <= 0 || newSize <= viewport) return 0;
            double fraction = Math.Min(1, Math.Max(0, (pointer - oldOrigin) / oldSize));
            return Math.Max(0, Math.Min(newSize - viewport, fraction * newSize - pointer));
        }
    }
}
