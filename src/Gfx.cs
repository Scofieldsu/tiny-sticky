using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace TinySticky {
    internal static class Gfx {
        internal static void FillBox(Graphics graphics, Rectangle bounds, int radius, Color fill, Color border) {
            if (bounds.Width <= 1 || bounds.Height <= 1) return;
            var shape = new Rectangle(bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
            using (GraphicsPath path = Rounded(shape, radius)) {
                if (!fill.IsEmpty)
                    using (var brush = new SolidBrush(fill)) graphics.FillPath(brush, path);
                if (!border.IsEmpty)
                    using (var pen = new Pen(border)) graphics.DrawPath(pen, path);
            }
        }

        internal static GraphicsPath Rounded(Rectangle r, int radius) {
            var path = new GraphicsPath();
            int d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 1) {
                path.AddRectangle(r);
                return path;
            }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static GraphicsPath Rounded(Rectangle r, int topLeft, int topRight, int bottomRight, int bottomLeft) {
            var path = new GraphicsPath();
            int limit = Math.Min(r.Width, r.Height);
            Corner(path, r.X, r.Y, Math.Min(topLeft * 2, limit), 180);
            Corner(path, r.Right, r.Y, Math.Min(topRight * 2, limit), 270);
            Corner(path, r.Right, r.Bottom, Math.Min(bottomRight * 2, limit), 0);
            Corner(path, r.X, r.Bottom, Math.Min(bottomLeft * 2, limit), 90);
            path.CloseFigure();
            return path;
        }

        static void Corner(GraphicsPath path, int x, int y, int d, int angle) {
            if (d <= 1) {
                path.AddLine(x, y, x, y);
                return;
            }
            int left = angle == 270 || angle == 0 ? x - d : x;
            int top = angle == 0 || angle == 90 ? y - d : y;
            path.AddArc(left, top, d, d, angle, 90);
        }

        internal static Color Hex(int rgb) {
            return Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
        }

        internal static Color Blend(Color top, Color under, float amount) {
            return Color.FromArgb(
                (int)Math.Round(top.R * amount + under.R * (1 - amount)),
                (int)Math.Round(top.G * amount + under.G * (1 - amount)),
                (int)Math.Round(top.B * amount + under.B * (1 - amount)));
        }
    }
}
