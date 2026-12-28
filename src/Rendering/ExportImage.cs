using System;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CodexMarkdownReader.Rendering
{
    internal static class ExportImage
    {
        public static string Read(string path, bool compactPhotos = false)
        {
            return ReadChecked(path,compactPhotos,null);
        }

        internal static string ReadChecked(string path,bool compactPhotos,Func<string,bool> verify)
        {
            if (!LinkPolicy.IsOrdinaryPath(path)) return null;
            path = Path.GetFullPath(path);
            try
            {
                string extension = Path.GetExtension(path).ToLowerInvariant();
                switch (extension)
                {
                    case ".png": case ".jpg": case ".jpeg": case ".gif": case ".bmp":
                    case ".webp": case ".ico": case ".tif": case ".tiff": case ".avif": break;
                    default: return null; // SVG may contain external resources and hidden text.
                }
                using (FileStream input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (MemoryStream clean = new MemoryStream())
                {
                    if (input.Length == 0 || input.Length > ImageCache.MaxFileBytes) return null;
                    if (verify!=null && !verify(path)) return null;
                    bool gif = extension == ".gif";
                    bool jpeg = compactPhotos && (extension == ".jpeg" || extension == ".jpg");
                    if (gif) WriteGif(input, clean);
                    else
                    {
                        if (!IsStaticImage(input, extension)) return null;
                        input.Position = 0;
                        WritePixels(input, clean, jpeg);
                    }
                    return "data:image/" + (gif ? "gif" : jpeg ? "jpeg" : "png") + ";base64," +
                        Convert.ToBase64String(clean.GetBuffer(), 0, checked((int)clean.Length));
                }
            }
            catch { return null; }
        }

        // Some installed WIC decoders only expose a poster frame for animated files.
        // Reject those formats explicitly rather than silently dropping the animation.
        private static bool IsStaticImage(Stream input, string extension)
        {
            var reader = new BinaryReader(input);
            byte[] h = ReadExact(reader, 16);
            switch (extension)
            {
                case ".png":
                    if (h[0] != 137 || Encoding.ASCII.GetString(h, 1, 3) != "PNG") return false;
                    input.Position = 8;
                    while (input.Position + 12 <= input.Length)
                    {
                        byte[] chunk = ReadExact(reader, 8);
                        long n = ((long)chunk[0] << 24) | ((long)chunk[1] << 16) | ((long)chunk[2] << 8) | chunk[3];
                        string kind = Encoding.ASCII.GetString(chunk, 4, 4);
                        if (kind == "acTL" || n + 4 > input.Length - input.Position) return false;
                        if (kind == "IDAT") return true;
                        input.Position += n + 4;
                    }
                    return false;
                case ".webp":
                    if (Encoding.ASCII.GetString(h, 0, 4) != "RIFF" || Encoding.ASCII.GetString(h, 8, 4) != "WEBP") return false;
                    if (Encoding.ASCII.GetString(h, 12, 4) != "VP8X") return true;
                    input.Position = 20;
                    return (reader.ReadByte() & 2) == 0;
                case ".avif":
                    if (Encoding.ASCII.GetString(h, 4, 4) != "ftyp") return false;
                    long length = ((long)h[0] << 24) | ((long)h[1] << 16) | ((long)h[2] << 8) | h[3];
                    if (length < 16 || length > input.Length || length > 4096) return false;
                    input.Position = 8;
                    string brands = Encoding.ASCII.GetString(ReadExact(reader, (int)length - 8));
                    return brands.Contains("avif") && !brands.Contains("avis");
                case ".jpg": case ".jpeg": return h[0] == 0xFF && h[1] == 0xD8;
                case ".bmp": return h[0] == 'B' && h[1] == 'M';
                case ".ico": return h[0] == 0 && h[1] == 0 && h[2] == 1 && h[3] == 0;
                case ".tif": case ".tiff":
                    return (h[0] == 'I' && h[1] == 'I' && h[2] == 42 && h[3] == 0) ||
                        (h[0] == 'M' && h[1] == 'M' && h[2] == 0 && h[3] == 42);
                default: return false;
            }
        }

        // Decode pixels into an independent frame. No source thumbnail, profile, EXIF,
        // arbitrary text chunks or bytes beyond the image are handed to the new encoder.
        internal static int Orientation(BitmapDecoder decoder, BitmapFrame frame)
        {
            try
            {
                int orientation = 1;
                if (decoder is JpegBitmapDecoder || decoder is TiffBitmapDecoder)
                {
                    BitmapMetadata meta = frame.Metadata as BitmapMetadata;
                    string query = decoder is JpegBitmapDecoder ? "/app1/ifd/{ushort=274}" : "/ifd/{ushort=274}";
                    object value = meta == null ? null : meta.GetQuery(query);
                    if (value is ushort) orientation = (ushort)value;
                }
    
                return orientation >= 1 && orientation <= 8 ? orientation : 1;
            }
            catch (Exception) { return 1; }
        }

        internal static BitmapSource Orient(BitmapSource pixels, int orientation)
        {
            Matrix matrix = Matrix.Identity;
            switch (orientation)
            {
                case 2: matrix.Scale(-1, 1); break;
                case 3: matrix.Scale(-1, -1); break;
                case 4: matrix.Scale(1, -1); break;
                case 5: matrix = new Matrix(0, 1, 1, 0, 0, 0); break;
                case 6: matrix.Rotate(90); break;
                case 7: matrix = new Matrix(0, -1, -1, 0, 0, 0); break;
                case 8: matrix.Rotate(270); break;
            }
            if (!matrix.IsIdentity) pixels = new TransformedBitmap(pixels, new MatrixTransform(matrix));
            return pixels;
        }

        private static void WritePixels(Stream input, Stream output, bool jpeg)
        {
            var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            BitmapFrame frame = decoder.Frames[0];
            if (decoder is IconBitmapDecoder)
            {
                foreach (BitmapFrame size in decoder.Frames)
                    if ((long)size.PixelWidth * size.PixelHeight > (long)frame.PixelWidth * frame.PixelHeight) frame = size;
            }
            else if (decoder.Frames.Count != 1) throw new NotSupportedException();
            long sourcePixels = (long)frame.PixelWidth * frame.PixelHeight;
            if (sourcePixels <= 0 || sourcePixels > ImageCache.MaxSourcePixels) throw new NotSupportedException();
            int orientation = Orientation(decoder, frame);
            BitmapSource decoded = frame;
            // Keep fine scientific lines at full resolution when safe, but bound both axes.
            const int maxSide = 10000;
            double factor = Math.Min(Math.Sqrt((double)ImageCache.MaxDecodePixels / sourcePixels),
                maxSide / (double)Math.Max(frame.PixelWidth, frame.PixelHeight));
            if (factor < 1)
            {
                input.Position = 0;
                var scaled = new BitmapImage();
                scaled.BeginInit();
                scaled.CacheOption = BitmapCacheOption.OnLoad;
                scaled.DecodePixelWidth = Math.Max(1, (int)Math.Floor(frame.PixelWidth * factor));
                scaled.DecodePixelHeight = Math.Max(1, (int)Math.Floor(frame.PixelHeight * factor));
                scaled.StreamSource = input;
                scaled.EndInit();
                decoded = scaled;
                if (decoded.PixelWidth > maxSide || decoded.PixelHeight > maxSide || (long)decoded.PixelWidth * decoded.PixelHeight > ImageCache.MaxDecodePixels) throw new NotSupportedException();
            }
            PixelFormat format = decoded.Format == PixelFormats.Gray16 ? PixelFormats.Gray16 :
                decoded.Format.BitsPerPixel > 32 ? PixelFormats.Rgba64 : PixelFormats.Bgra32;
            BitmapSource pixels = new FormatConvertedBitmap(decoded, format, null, 0);
            pixels = Orient(pixels, orientation);
            int stride = checked(pixels.PixelWidth * format.BitsPerPixel / 8);
            byte[] buffer = new byte[checked(stride * pixels.PixelHeight)];
            pixels.CopyPixels(buffer, stride, 0);
            ClearTransparent(buffer,format);
            var clean = BitmapSource.Create(pixels.PixelWidth, pixels.PixelHeight, 96, 96, format, null, buffer, stride);
            BitmapEncoder encoder = jpeg ? (BitmapEncoder)new JpegBitmapEncoder { QualityLevel = 92 } : new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(clean));
            encoder.Save(output);
        }

        // An alpha of zero hides RGB visually but does not remove it from a PNG.
        internal static void ClearTransparent(byte[] buffer, PixelFormat format)
        {
            if (format==PixelFormats.Bgra32)
            {
                for (int i=0;i<buffer.Length;i+=4)
                    if (buffer[i+3]==0) buffer[i]=buffer[i+1]=buffer[i+2]=0;
            }
            else if (format==PixelFormats.Rgba64)
            {
                for (int i=0;i<buffer.Length;i+=8)
                    if ((buffer[i+6]|buffer[i+7])==0)
                        buffer[i]=buffer[i+1]=buffer[i+2]=buffer[i+3]=buffer[i+4]=buffer[i+5]=0;
            }
        }

        // GIF uses sub-blocks for comments, XMP, application data and the actual
        // image stream. Rebuild only display records and the standardized looping record.
        private static void WriteGif(Stream input, Stream output)
        {
            var reader = new BinaryReader(input);
            var writer = new BinaryWriter(output);
            byte[] screen = ReadExact(reader, 13);
            string version = Encoding.ASCII.GetString(screen, 0, 6);
            if (version != "GIF89a" && version != "GIF87a") throw new InvalidDataException();
            int width = BitConverter.ToUInt16(screen, 6), height = BitConverter.ToUInt16(screen, 8), frames = 0;
            long pixelsUsed = 0;
            if (width == 0 || height == 0 || width > 10000 || height > 10000 || (long)width * height > ImageCache.MaxDecodePixels) throw new InvalidDataException();
            writer.Write(screen);
            CopyPalette(reader, writer, screen[10]);
            bool hasFrame = false;
            while (true)
            {
                int marker = reader.ReadByte();
                if (marker == 0x3B && hasFrame) { writer.Write((byte)marker); return; }
                if (marker == 0x2C)
                {
                    writer.Write((byte)marker);
                    byte[] descriptor = ReadExact(reader, 9);
                    int w = BitConverter.ToUInt16(descriptor, 4), h = BitConverter.ToUInt16(descriptor, 6);
                    pixelsUsed += (long)width * height;
                    if (w == 0 || h == 0 || w + BitConverter.ToUInt16(descriptor, 0) > width ||
                        h + BitConverter.ToUInt16(descriptor, 2) > height || ++frames > 1000 ||
                        pixelsUsed > 250000000) throw new InvalidDataException();
                    writer.Write(descriptor);
                    CopyPalette(reader, writer, descriptor[8]);
                    int minimum = reader.ReadByte();
                    if (minimum < 2 || minimum > 8) throw new InvalidDataException();
                    byte[] pixels = ReadBlocks(reader);
                    int length = GifPixelLength(pixels, minimum);
                    writer.Write((byte)minimum);
                    for (int p = 0; p < length; p += 255)
                    {
                        int size = Math.Min(255, length - p);
                        writer.Write((byte)size);
                        writer.Write(pixels, p, size);
                    }
                    writer.Write((byte)0);
                    hasFrame = true;
                    continue;
                }
                if (marker != 0x21) throw new InvalidDataException();
                int label = reader.ReadByte();
                if (label == 0xF9)
                {
                    if (reader.ReadByte() != 4) throw new InvalidDataException();
                    byte[] control = ReadExact(reader, 4);
                    if (reader.ReadByte() != 0) throw new InvalidDataException();
                    writer.Write(new byte[] { 0x21, 0xF9, 4 });
                    writer.Write(control); // frame delay, disposal and transparency
                    writer.Write((byte)0);
                }
                else if (label == 0xFF)
                {
                    string app = Encoding.ASCII.GetString(ReadExact(reader, reader.ReadByte()));
                    byte[] data = ReadBlocks(reader);
                    if ((app == "NETSCAPE2.0" || app == "ANIMEXTS1.0") && data.Length >= 3 && data[0] == 1)
                    {
                        writer.Write(new byte[] { 0x21, 0xFF, 11 });
                        writer.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
                        writer.Write(new byte[] { 3, 1, data[1], data[2], 0 });
                    }
                }
                else if (label == 1) throw new NotSupportedException(); // Visible plain-text extension.
                else ReadBlocks(reader);
            }
        }

        private static void CopyPalette(BinaryReader reader, BinaryWriter writer, int flags)
        {
            if ((flags & 128) != 0) writer.Write(ReadExact(reader, 3 * (2 << (flags & 7))));
        }

        private static byte[] ReadExact(BinaryReader reader, int count)
        {
            byte[] data = reader.ReadBytes(count);
            if (data.Length != count) throw new EndOfStreamException();
            return data;
        }

        private static byte[] ReadBlocks(BinaryReader reader)
        {
            using (var data = new MemoryStream())
            {
                int count;
                while ((count = reader.ReadByte()) != 0) data.Write(ReadExact(reader, count), 0, count);
                return data.ToArray();
            }
        }

        // Locate the LZW end code. Padding after it, even inside an image data
        // sub-block, is not part of the pixels and must not be shared.
        private static int GifPixelLength(byte[] data, int minimum)
        {
            int clear = 1 << minimum, end = clear + 1;
            int width = minimum + 1, next = end + 1, bit = 0;
            bool previous = false;
            while (bit + width <= data.Length * 8)
            {
                int offset = bit / 8, packed = data[offset];
                if (offset + 1 < data.Length) packed |= data[offset + 1] << 8;
                if (offset + 2 < data.Length) packed |= data[offset + 2] << 16;
                int code = (packed >> (bit % 8)) & ((1 << width) - 1);
                bit += width;
                if (code == end)
                {
                    if (bit % 8 != 0) data[bit / 8] &= (byte)((1 << (bit % 8)) - 1);
                    return (bit + 7) / 8;
                }
                if (code == clear) { width = minimum + 1; next = end + 1; previous = false; continue; }
                if (code > next || (!previous && code >= clear)) throw new InvalidDataException();
                if (previous && next < 4096 && ++next == (1 << width) && width < 12) width++;
                previous = true;
            }
            throw new InvalidDataException();
        }
    }
}
