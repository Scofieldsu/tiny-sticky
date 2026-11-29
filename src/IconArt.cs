using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace TinySticky {
    internal static class IconArt {
        static readonly Color Fill = Color.FromArgb(255, 206, 92);
        static readonly Color Ink = Color.FromArgb(92, 58, 16);
        static readonly int[] FileSizes = { 16, 20, 24, 32, 48, 256 };

        internal static Bitmap Draw(int size, Color status) {
            var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics graphics = Graphics.FromImage(bitmap)) {
                graphics.Clear(Color.Transparent);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float inset = size / 32f;
                using (var brush = new SolidBrush(Fill))
                    graphics.FillEllipse(brush, inset, inset, size - inset * 2, size - inset * 2);

                int barW = Even(size, Math.Max(6, (int)Math.Round(size * 0.52)));
                int barH = Math.Max(2, (int)Math.Round(size * 0.13));
                int stemW = Even(size, Math.Max(2, (int)Math.Round(size * 0.14)));
                int top = (int)Math.Round(size * 0.26);
                int bottom = (int)Math.Round(size * 0.76);
                graphics.SmoothingMode = SmoothingMode.None;
                graphics.PixelOffsetMode = PixelOffsetMode.None;
                using (var brush = new SolidBrush(Ink)) {
                    graphics.FillRectangle(brush, (size - barW) / 2, top, barW, barH);
                    graphics.FillRectangle(brush, (size - stemW) / 2, top, stemW, bottom - top);
                }

                if (!status.IsEmpty) {
                    graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    float outer = size * 0.5f;
                    float ring = Math.Max(1f, size * 0.07f);
                    float x = size - outer;
                    using (var brush = new SolidBrush(Color.White))
                        graphics.FillEllipse(brush, x, x, outer, outer);
                    using (var brush = new SolidBrush(status))
                        graphics.FillEllipse(brush, x + ring, x + ring, outer - ring * 2, outer - ring * 2);
                }
            }
            return bitmap;
        }

        internal static Icon MakeIcon(int size, Color status) {
            using (Bitmap bitmap = Draw(size, status)) {
                IntPtr handle = bitmap.GetHicon();
                try {
                    using (Icon borrowed = Icon.FromHandle(handle))
                        return (Icon)borrowed.Clone();
                } finally {
                    DestroyIcon(handle);
                }
            }
        }

        internal static void WritePng(string path, int size) {
            string full = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (Bitmap bitmap = Draw(size, Color.Empty))
                bitmap.Save(full, ImageFormat.Png);
        }

        internal static void WriteIco(string path) {
            var images = new List<byte[]>();
            foreach (int size in FileSizes) {
                using (Bitmap bitmap = Draw(size, Color.Empty))
                    images.Add(size >= 48 ? Png(bitmap) : Dib(bitmap));
            }
            string full = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var stream = File.Create(full))
            using (var writer = new BinaryWriter(stream)) {
                writer.Write((short)0);
                writer.Write((short)1);
                writer.Write((short)FileSizes.Length);
                int offset = 6 + 16 * FileSizes.Length;
                for (int i = 0; i < FileSizes.Length; i++) {
                    int size = FileSizes[i];
                    writer.Write((byte)(size >= 256 ? 0 : size));
                    writer.Write((byte)(size >= 256 ? 0 : size));
                    writer.Write((byte)0);
                    writer.Write((byte)0);
                    writer.Write((short)1);
                    writer.Write((short)32);
                    writer.Write(images[i].Length);
                    writer.Write(offset);
                    offset += images[i].Length;
                }
                foreach (byte[] image in images) writer.Write(image);
            }
        }

        static int Even(int size, int value) {
            return (size - value) % 2 == 0 ? value : value + 1;
        }

        static byte[] Png(Bitmap bitmap) {
            using (var stream = new MemoryStream()) {
                bitmap.Save(stream, ImageFormat.Png);
                return stream.ToArray();
            }
        }

        // Small icon entries are stored as bottom-up BGRA bitmaps followed by a 1-bit mask.
        static byte[] Dib(Bitmap bitmap) {
            int size = bitmap.Width;
            int maskStride = (size + 31) / 32 * 4;
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream)) {
                writer.Write(40);
                writer.Write(size);
                writer.Write(size * 2);
                writer.Write((short)1);
                writer.Write((short)32);
                writer.Write(0);
                writer.Write(size * size * 4 + maskStride * size);
                writer.Write(0);
                writer.Write(0);
                writer.Write(0);
                writer.Write(0);
                BitmapData data = bitmap.LockBits(new Rectangle(0, 0, size, size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try {
                    var row = new byte[size * 4];
                    var mask = new byte[maskStride * size];
                    for (int y = size - 1; y >= 0; y--) {
                        Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), row, 0, row.Length);
                        writer.Write(row);
                        int maskRow = (size - 1 - y) * maskStride;
                        for (int x = 0; x < size; x++) {
                            if (row[x * 4 + 3] == 0) mask[maskRow + x / 8] |= (byte)(0x80 >> (x % 8));
                        }
                    }
                    writer.Write(mask);
                } finally {
                    bitmap.UnlockBits(data);
                }
                writer.Flush();
                return stream.ToArray();
            }
        }

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr handle);
    }
}
