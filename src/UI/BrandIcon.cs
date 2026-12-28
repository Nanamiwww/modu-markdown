using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CodexMarkdownReader.UI
{
    internal static class BrandIcon
    {
        private static readonly BitmapImage mark = Load();
        private static BitmapImage Load()
        {
            var image = new BitmapImage();
            using (var stream = typeof(BrandIcon).Assembly.GetManifestResourceStream("ModuBrand.png"))
            {
                if (stream == null) return null;
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
            }
            return image;
        }

        public static FrameworkElement Create(double size)
        {
            var icon = new Image { Source = mark, Width = size, Height = size, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            return icon;
        }
    }
}
