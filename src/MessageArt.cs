using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

namespace TinySticky {
    // Fonts and text helpers for the settings window and the message pictures, sized for one DPI.
    // Every drawing helper accepts a null Graphics and then only measures.
    internal sealed class Kit : IDisposable {
        internal static readonly Color Plain = Gfx.Hex(0x1f1f1f);
        internal static readonly Color Sub = Gfx.Hex(0x616161);
        internal static readonly Color Faint = Gfx.Hex(0x8a8a8a);
        internal static readonly Color Border = Gfx.Hex(0xd6d6d6);
        internal static readonly Color Frame = Gfx.Hex(0xe3e3e3);
        internal static readonly Color Divider = Gfx.Hex(0xefefef);
        internal static readonly Color Accent = Gfx.Hex(0x5c3a10);
        internal static readonly Color Ink = Gfx.Hex(0x3e2c16);
        internal static readonly Color Soft = Gfx.Hex(0xf6f6f4);
        internal static readonly Color Link = Gfx.Hex(0x0f6cbd);
        internal static readonly Color Good = Gfx.Hex(0x1b7f3a);
        internal static readonly Color Bad = Gfx.Hex(0xc62828);
        internal static readonly Color Warn = Gfx.Hex(0xbf6200);
        internal static readonly Color Yellow = Gfx.Hex(0xffce5c);

        const TextFormatFlags LineFlags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
        const TextFormatFlags WrapFlags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak |
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        const TextFormatFlags MeasureFlags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

        internal readonly int Dpi;
        internal readonly Font Body, Bold, Small, SmallBold, Field, FieldBold, Mono, H2, Card, Title, Header, Badge, Tag;

        internal Kit(int dpi) {
            Dpi = dpi;
            Body = Make(13f, FontStyle.Regular);
            Bold = Make(13f, FontStyle.Bold);
            Small = Make(12f, FontStyle.Regular);
            SmallBold = Make(12f, FontStyle.Bold);
            Field = Make(12.5f, FontStyle.Regular);
            FieldBold = Make(12.5f, FontStyle.Bold);
            Mono = new Font("Consolas", 12.5f * dpi / 96f, FontStyle.Regular, GraphicsUnit.Pixel);
            H2 = Make(14f, FontStyle.Bold);
            Card = Make(13.5f, FontStyle.Bold);
            Title = Make(14f, FontStyle.Bold);
            Header = Make(14.5f, FontStyle.Bold);
            Badge = Make(12f, FontStyle.Bold);
            Tag = Make(11f, FontStyle.Regular);
        }

        Font Make(float pixels, FontStyle style) {
            return new Font("Microsoft YaHei UI", pixels * Dpi / 96f, style, GraphicsUnit.Pixel);
        }

        internal int S(float dip) {
            return (int)Math.Round(dip * Dpi / 96f);
        }

        internal static Size Measure(string text, Font font) {
            return TextRenderer.MeasureText(text ?? "", font, new Size(int.MaxValue, int.MaxValue), MeasureFlags);
        }

        internal static int LineHeight(Font font) {
            return Measure("国", font).Height;
        }

        // One line with its top at y, cut with an ellipsis past max; returns the width used.
        internal static int Text(Graphics g, string text, Font font, Color color, int x, int y, int max = int.MaxValue) {
            if (string.IsNullOrEmpty(text) || max <= 0) return 0;
            Size size = Measure(text, font);
            bool cut = size.Width > max;
            int width = cut ? max : size.Width;
            if (g != null) TextRenderer.DrawText(g, text, font, new Rectangle(x, y, cut ? width : width + 2, size.Height), color, LineFlags);
            return width;
        }

        internal static int Mid(Graphics g, string text, Font font, Color color, int x, int top, int height, int max = int.MaxValue) {
            return Text(g, text, font, color, x, top + (height - LineHeight(font)) / 2, max);
        }

        internal static int Wrapped(Graphics g, string text, Font font, Color color, int x, int y, int width) {
            if (string.IsNullOrEmpty(text) || width <= 0) return 0;
            Size size = TextRenderer.MeasureText(text, font, new Size(width, int.MaxValue), WrapFlags);
            if (g != null) TextRenderer.DrawText(g, text, font, new Rectangle(x, y, width, size.Height), color, WrapFlags);
            return size.Height;
        }

        internal static void Centered(Graphics g, string text, Font font, Color color, Rectangle bounds) {
            if (g == null) return;
            TextRenderer.DrawText(g, text, font, bounds, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        internal static Color ToneColor(Tone tone) {
            switch (tone) {
                case Tone.Bad: return Bad;
                case Tone.Warn: return Warn;
                case Tone.Good: return Good;
                default: return Sub;
            }
        }

        public void Dispose() {
            foreach (Font font in new[] { Body, Bold, Small, SmallBold, Field, FieldBold, Mono, H2, Card, Title, Header, Badge, Tag })
                font.Dispose();
        }
    }

    internal sealed class Exhibit {
        public string Caption;
        public string Note;
        public string Time;
        public DingTalkText DingTalk;
        public TeamsText Teams;
    }

    // Draws a DingTalk bubble or a Teams card the way the chat apps show them.
    internal static class MessageArt {
        static readonly Color DingBlue = Gfx.Hex(0x1677ff);
        static readonly Color TeamsPurple = Gfx.Hex(0x5b5fc7);

        // framed: inside a white box with a gray bubble, as in the settings preview;
        // otherwise the chat row on a pane, as in the README picture.
        internal static int DingTalk(Graphics g, Kit k, int x, int y, int width, DingTalkText t, string time, bool framed) {
            if (g != null && framed) {
                int total = DingTalk(null, k, x, y, width, t, time, true);
                Gfx.FillBox(g, new Rectangle(x, y, width, total), k.S(8), Color.White, Gfx.Hex(0xe6e6e6));
            }
            int top = y;
            int pad = framed ? k.S(12) : 0;
            x += pad;
            width -= pad * 2;
            y += pad;
            int avatar = k.S(framed ? 30 : 32);
            if (g != null) {
                Gfx.FillBox(g, new Rectangle(x, y, avatar, avatar), k.S(8), Kit.Yellow, Color.Empty);
                Kit.Centered(g, "T", k.Bold, Kit.Accent, new Rectangle(x, y, avatar, avatar));
            }
            int nx = x + avatar + k.S(8);
            nx += Kit.Mid(g, "Tiny 告警", k.Small, Gfx.Hex(0x666666), nx, y, avatar) + k.S(5);
            Size tag = Kit.Measure("机器人", k.Tag);
            var tagBox = new Rectangle(nx, y + (avatar - tag.Height - k.S(2)) / 2, tag.Width + k.S(8), tag.Height + k.S(2));
            if (g != null) {
                Gfx.FillBox(g, tagBox, k.S(3), Gfx.Hex(0xe8f0ff), Color.Empty);
                Kit.Centered(g, "机器人", k.Tag, DingBlue, tagBox);
            }
            if (!string.IsNullOrEmpty(time)) Kit.Mid(g, time, k.Small, Gfx.Hex(0x666666), tagBox.Right + k.S(10), y, avatar);
            y += avatar + k.S(8);

            int indent = framed ? 0 : k.S(40);
            int bx = x + indent;
            int bw = width - indent;
            int px = k.S(framed ? 12 : 14);
            int py = k.S(framed ? 10 : 11);
            int inner = Bubble(null, k, bx + px, y + py, bw - px * 2, t);
            if (g != null) {
                var shape = new Rectangle(bx, y, bw - 1, inner + py * 2 - 1);
                using (GraphicsPath path = Gfx.Rounded(shape, k.S(4), k.S(12), k.S(12), k.S(12))) {
                    using (var brush = new SolidBrush(framed ? Gfx.Hex(0xf2f3f5) : Color.White)) g.FillPath(brush, path);
                    if (!framed) using (var pen = new Pen(Gfx.Hex(0xebebeb))) g.DrawPath(pen, path);
                }
                Bubble(g, k, bx + px, y + py, bw - px * 2, t);
            }
            y += inner + py * 2;
            return y + pad - top;
        }

        static int Bubble(Graphics g, Kit k, int x, int y, int width, DingTalkText t) {
            int top = y;
            int gap = k.S(4);
            y += Kit.Wrapped(g, t.Title, k.Title, Kit.Plain, x, y, width) + k.S(5);
            foreach (string line in t.Lines) y += Kit.Wrapped(g, line, k.Body, Kit.Plain, x, y, width) + gap;
            int bullet = Kit.Measure("•  ", k.Body).Width;
            foreach (AlertLine entry in t.Entries) {
                int lx = x;
                lx += Kit.Text(g, "•", k.Body, Kit.Plain, lx, y);
                lx = x + bullet;
                lx += Kit.Text(g, entry.Name, k.Bold, Kit.Plain, lx, y, x + width - lx);
                Kit.Text(g, " " + entry.State, k.Body, Kit.Plain, lx, y, x + width - lx);
                y += Kit.LineHeight(k.Body) + k.S(1);
                y += Kit.Wrapped(g, entry.Detail, k.Small, Kit.Sub, x + bullet, y, width - bullet) + gap + k.S(2);
            }
            if (!string.IsNullOrEmpty(t.At)) y += Kit.Wrapped(g, t.At, k.Body, DingBlue, x, y, width) + gap;
            y += Kit.Wrapped(g, t.Foot, k.Small, Kit.Faint, x, y, width);
            return y - top;
        }

        internal static int Teams(Graphics g, Kit k, int x, int y, int width, TeamsText t, string time, bool framed) {
            if (g != null && framed) {
                int total = Teams(null, k, x, y, width, t, time, true);
                Gfx.FillBox(g, new Rectangle(x, y, width, total), k.S(8), Color.White, Gfx.Hex(0xe6e6e6));
            }
            int top = y;
            int pad = framed ? k.S(12) : 0;
            x += pad;
            width -= pad * 2;
            y += pad;
            int avatar = k.S(framed ? 30 : 32);
            if (g != null) {
                using (var brush = new SolidBrush(TeamsPurple)) g.FillEllipse(brush, x, y, avatar - 1, avatar - 1);
                Kit.Centered(g, "W", k.Bold, Color.White, new Rectangle(x, y, avatar, avatar));
            }
            int nx = x + avatar + k.S(8);
            nx += Kit.Mid(g, "运维值班 通过 Workflows", k.Small, Gfx.Hex(0x666666), nx, y, avatar, x + width - nx);
            if (!string.IsNullOrEmpty(time)) Kit.Mid(g, time, k.Small, Gfx.Hex(0x666666), nx + k.S(10), y, avatar);
            y += avatar + k.S(8);
            int indent = framed ? 0 : k.S(40);
            y += Card(g, k, x + indent, y, width - indent, t);
            return y + pad - top;
        }

        static int Card(Graphics g, Kit k, int x, int y, int width, TeamsText t) {
            if (g != null) {
                int total = Card(null, k, x, y, width, t);
                Gfx.FillBox(g, new Rectangle(x, y, width, total), k.S(8), Color.White, Gfx.Hex(0xe1e1e1));
            }
            int top = y;
            int hp = k.S(14);
            int bar = k.S(4);
            Color fill, ink, edge;
            switch (t.Tone) {
                case Tone.Bad: fill = Gfx.Hex(0xfdecea); ink = Gfx.Hex(0xa4262c); edge = Kit.Bad; break;
                case Tone.Good: fill = Gfx.Hex(0xe8f5ea); ink = Gfx.Hex(0x1b6b34); edge = Kit.Good; break;
                default: fill = Gfx.Hex(0xeef0fa); ink = Gfx.Hex(0x33358a); edge = TeamsPurple; break;
            }
            int headH = Kit.Wrapped(null, t.Header, k.Header, ink, x + hp + bar, y, width - hp * 2 - bar) + k.S(20);
            if (g != null) {
                var shape = new Rectangle(x + 1, y + 1, width - 3, headH - 1);
                using (GraphicsPath path = Gfx.Rounded(shape, k.S(7), k.S(7), 0, 0)) {
                    using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
                    GraphicsState state = g.Save();
                    g.SetClip(path, CombineMode.Intersect);
                    using (var brush = new SolidBrush(edge)) g.FillRectangle(brush, x + 1, y + 1, bar, headH);
                    g.Restore(state);
                }
                Kit.Wrapped(g, t.Header, k.Header, ink, x + hp + bar, y + k.S(10), width - hp * 2 - bar);
            }
            y += headH + k.S(10);
            int cx = x + hp;
            int cw = width - hp * 2;
            if (t.Facts.Count > 0) {
                int keyW = k.S(70);
                foreach (KeyValuePair<string, string> fact in t.Facts) {
                    Kit.Text(g, fact.Key, k.FieldBold, Kit.Sub, cx, y, keyW - k.S(6));
                    int h = Kit.Wrapped(g, fact.Value, k.Field, Kit.Plain, cx + keyW, y, cw - keyW);
                    y += Math.Max(h, Kit.LineHeight(k.Field)) + k.S(4);
                }
                y += k.S(4);
            }
            bool first = true;
            foreach (AlertLine entry in t.Entries) {
                if (!first) {
                    if (g != null) using (var pen = new Pen(Gfx.Hex(0xf0f0f0))) g.DrawLine(pen, cx, y, cx + cw, y);
                    y += k.S(6);
                }
                int lx = cx + Kit.Text(g, entry.Name, k.Bold, Kit.Plain, cx, y, cw);
                Kit.Text(g, "  " + entry.State, k.Field, Kit.ToneColor(entry.Tone), lx, y + (Kit.LineHeight(k.Bold) - Kit.LineHeight(k.Field)) / 2, cx + cw - lx);
                y += Kit.LineHeight(k.Bold) + k.S(2);
                y += Kit.Wrapped(g, entry.Detail, k.Field, Gfx.Hex(0x555555), cx, y, cw) + k.S(8);
                first = false;
            }
            foreach (string line in t.Lines) y += Kit.Wrapped(g, line, k.Field, Kit.Plain, cx, y, cw) + k.S(6);
            y += k.S(2);
            int footH = k.S(28);
            int buttonW = 0;
            if (!string.IsNullOrEmpty(t.ButtonText)) {
                buttonW = Kit.Measure(t.ButtonText, k.FieldBold).Width + k.S(28);
                var button = new Rectangle(x + width - hp - buttonW, y, buttonW, footH);
                if (g != null) {
                    Gfx.FillBox(g, button, k.S(4), Color.White, Gfx.Hex(0xc7c7c7));
                    Kit.Centered(g, t.ButtonText, k.FieldBold, Kit.Plain, button);
                }
            }
            Kit.Mid(g, t.Foot, k.Small, Kit.Faint, cx, y, footH, cw - buttonW - k.S(10));
            y += footH + k.S(12);
            return y - top;
        }

        // The README picture: several finished messages side by side on one opaque panel.
        internal static Bitmap Gallery(Kit k, IList<Exhibit> exhibits, int columns) {
            int pad = k.S(32);
            int cell = k.S(440);
            int gapX = k.S(26);
            int gapY = k.S(30);
            int paneTop = Kit.LineHeight(k.Bold) + k.S(8);
            int rows = (exhibits.Count + columns - 1) / columns;
            var heights = new int[rows];
            for (int i = 0; i < exhibits.Count; i++)
                heights[i / columns] = Math.Max(heights[i / columns], Pane(null, k, 0, 0, cell, exhibits[i]));
            int width = pad * 2 + columns * cell + (columns - 1) * gapX;
            int height = pad * 2 + (rows - 1) * gapY;
            foreach (int h in heights) height += paneTop + h;
            var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bitmap)) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Gfx.Hex(0xfbfbfa));
                int y = pad;
                for (int row = 0; row < rows; row++) {
                    for (int col = 0; col < columns; col++) {
                        int i = row * columns + col;
                        if (i >= exhibits.Count) break;
                        int x = pad + col * (cell + gapX);
                        Exhibit exhibit = exhibits[i];
                        int cx = x + k.S(2);
                        cx += Kit.Text(g, exhibit.Caption, k.Bold, Kit.Ink, cx, y) + k.S(8);
                        Kit.Text(g, exhibit.Note, k.Small, Kit.Sub, cx, y + (Kit.LineHeight(k.Bold) - Kit.LineHeight(k.Small)) / 2, x + cell - cx);
                        var pane = new Rectangle(x, y + paneTop, cell, heights[row]);
                        Gfx.FillBox(g, pane, k.S(10), exhibit.Teams != null ? Gfx.Hex(0xf5f5f5) : Gfx.Hex(0xf5f6f8), Gfx.Hex(0xe4e6ea));
                        Pane(g, k, pane.X, pane.Y, cell, exhibit);
                    }
                    y += paneTop + heights[row] + gapY;
                }
            }
            return bitmap;
        }

        static int Pane(Graphics g, Kit k, int x, int y, int width, Exhibit exhibit) {
            int pad = k.S(16);
            int inner = exhibit.Teams != null
                ? Teams(g, k, x + pad, y + pad, width - pad * 2, exhibit.Teams, exhibit.Time, false)
                : DingTalk(g, k, x + pad, y + pad, width - pad * 2, exhibit.DingTalk, exhibit.Time, false);
            return inner + pad * 2;
        }
    }
}
