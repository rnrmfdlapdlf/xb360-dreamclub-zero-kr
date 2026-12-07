using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Reflection;

namespace DreamClubZeroKoreanPatcher
{
    internal static class TitleInfoPatcher
    {
        internal static string PatchVersion
        {
            get
            {
                var version = (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
                    typeof(TitleInfoPatcher).Assembly, typeof(AssemblyInformationalVersionAttribute));
                return version == null ? "v" + File.GetLastWriteTime(typeof(TitleInfoPatcher).Assembly.Location).ToString("yyMMdd") : version.InformationalVersion;
            }
        }

        // Resource 3 is the transparent 1280x720 title overlay, as in Dream Club.
        internal static void Apply(byte[] xpr, string fontPath, string previewPath)
        {
            if (xpr.Length < 16 || System.Text.Encoding.ASCII.GetString(xpr, 0, 4) != "XPR2" || RuntimeMetadataBuilder.Be32(xpr, 12) != 8)
                throw new InvalidDataException("제로 타이틀 XPR 형식이 다릅니다.");
            int metadata = checked((int)RuntimeMetadataBuilder.Be32(xpr, 0x10 + 3 * 0x10 + 4));
            uint fetch0 = RuntimeMetadataBuilder.Be32(xpr, metadata + 0x28);
            uint fetch1 = RuntimeMetadataBuilder.Be32(xpr, metadata + 0x2C);
            uint dimensions = RuntimeMetadataBuilder.Be32(xpr, metadata + 0x30);
            int width = (int)(dimensions & 0x1FFF) + 1, height = (int)((dimensions >> 13) & 0x1FFF) + 1;
            int pitch = (int)((fetch0 >> 22) & 0x1FF) << 5;
            int start = checked(12 + (int)RuntimeMetadataBuilder.Be32(xpr, 4) + (int)(fetch1 >> 12) * 4096);
            if (width != 1280 || height != 720 || pitch != 1280 || (fetch1 & 63) != 6 ||
                ((fetch1 >> 6) & 3) != 2 || (fetch0 & 0x80000000) == 0)
                throw new InvalidDataException("제로 타이틀 오버레이의 텍스처 형식이 다릅니다.");
            using (Bitmap bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb))
            using (PrivateFontCollection fonts = new PrivateFontCollection())
            {
                Rectangle all = new Rectangle(0, 0, width, height);
                BitmapData locked = bitmap.LockBits(all, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                byte[] pixels = new byte[locked.Stride * height];
                for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                {
                    int source = start + Tiled2D(x, y, pitch), destination = y * locked.Stride + x * 4;
                    RuntimeMetadataBuilder.CheckSpan(xpr.Length, source, 4);
                    pixels[destination] = xpr[source + 3]; pixels[destination + 1] = xpr[source + 2];
                    pixels[destination + 2] = xpr[source + 1]; pixels[destination + 3] = xpr[source];
                }
                System.Runtime.InteropServices.Marshal.Copy(pixels, 0, locked.Scan0, pixels.Length);
                bitmap.UnlockBits(locked);
                fonts.AddFontFile(fontPath);
                Draw(bitmap, fonts.Families[0], "한글패치 " + PatchVersion, new RectangleF(28, 638, 320, 30), 25);
                Draw(bitmap, fonts.Families[0], "by Gideon", new RectangleF(28, 670, 220, 25), 20);
                bitmap.Save(previewPath, ImageFormat.Png);
                using (Bitmap visible = new Bitmap(width, height, PixelFormat.Format32bppArgb))
                using (Graphics graphics = Graphics.FromImage(visible))
                {
                    graphics.Clear(Color.FromArgb(36, 39, 49));
                    graphics.DrawImageUnscaled(bitmap, 0, 0);
                    visible.Save(Path.ChangeExtension(previewPath, ".visible.png"), ImageFormat.Png);
                }
                locked = bitmap.LockBits(all, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                System.Runtime.InteropServices.Marshal.Copy(locked.Scan0, pixels, 0, pixels.Length);
                bitmap.UnlockBits(locked);
                for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                {
                    int source = y * locked.Stride + x * 4, destination = start + Tiled2D(x, y, pitch);
                    xpr[destination] = pixels[source + 3]; xpr[destination + 1] = pixels[source + 2];
                    xpr[destination + 2] = pixels[source + 1]; xpr[destination + 3] = pixels[source];
                }
            }
        }

        private static void Draw(Bitmap bitmap, FontFamily family, string text, RectangleF target, float size)
        {
            using (GraphicsPath path = new GraphicsPath())
            using (StringFormat format = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                format.FormatFlags |= StringFormatFlags.NoWrap;
                path.AddString(text, family, (int)FontStyle.Regular, size, PointF.Empty, format);
                RectangleF bounds = path.GetBounds();
                float scale = Math.Min(1, Math.Min(target.Width / Math.Max(1, bounds.Width), target.Height / Math.Max(1, bounds.Height)));
                using (Matrix transform = new Matrix()) { transform.Scale(scale, scale); path.Transform(transform); }
                bounds = path.GetBounds();
                using (Matrix transform = new Matrix())
                { transform.Translate(target.X - bounds.X, target.Y + (target.Height - bounds.Height) / 2 - bounds.Y); path.Transform(transform); }
                using (Graphics graphics = Graphics.FromImage(bitmap))
                using (Pen outline = new Pen(Color.FromArgb(255, 20, 47, 75), 2.4F) { LineJoin = LineJoin.Round })
                using (SolidBrush fill = new SolidBrush(Color.White))
                {
                    graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    graphics.DrawPath(outline, path); graphics.FillPath(fill, path);
                }
            }
        }

        private static int Tiled2D(int x, int y, int pitch)
        {
            int outer = (((y >> 5) * (pitch >> 5)) + (x >> 5)) << 6;
            int inner = (((y >> 1) & 7) << 3) | (x & 7);
            int bytes = (outer | inner) << 2;
            int bank = (y >> 4) & 1;
            int pipe = ((x >> 3) & 3) ^ (((y >> 3) & 1) << 1);
            return ((y & 1) << 4) | (pipe << 6) | (bank << 11) | (bytes & 15) |
                (((bytes >> 4) & 1) << 5) | (((bytes >> 5) & 7) << 8) | ((bytes >> 8) << 12);
        }
    }
}
