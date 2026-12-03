using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace TinySticky {
    internal sealed class StickyForm : Form {
        static readonly Color Good = Color.FromArgb(27, 127, 58);
        static readonly Color Bad = Color.FromArgb(198, 40, 40);
        static readonly Color Warn = Color.FromArgb(191, 98, 0);
        const int UnknownPreview = 6;
        static readonly TextFormatFlags LeftText =
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        static readonly TextFormatFlags RightText =
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        static readonly TextFormatFlags CenterText =
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        static readonly TextFormatFlags PathText =
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
            TextFormatFlags.SingleLine | TextFormatFlags.PathEllipsis | TextFormatFlags.NoPrefix;
        static readonly TextFormatFlags MeasureFlags =
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        static readonly TextFormatFlags WrapText =
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak |
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

        readonly WindowSettings _settings;
        readonly bool _persist;
        readonly bool _fixedNote;
        readonly List<DrawOp> _ops = new List<DrawOp>();
        readonly List<RowHit> _hits = new List<RowHit>();
        readonly ContextMenuStrip _menu = new ContextMenuStrip();
        readonly Timer _scanTimer = new Timer();
        readonly Timer _saveTimer = new Timer();
        readonly HealthMemory _health = new HealthMemory(2);
        readonly Dictionary<string, StateMemory> _history = new Dictionary<string, StateMemory>();

        bool _anchored;
        bool _suppress;
        bool _collapsed;
        bool _scanning;
        bool _inLayout;
        bool _ready;
        bool _balloonShown;
        bool _baseline;
        Board _board;
        NotifyIcon _tray;
        Notifier _notifier;
        NotifyForm _notifyForm;
        Icon _icon;
        Icon _trayIcon;
        Color _iconStatus;
        bool _iconStatusSet;
        Font _titleFont;
        Font _bodyFont;
        Font _boldFont;
        Font _smallFont;
        Font _smallBoldFont;
        int _headerHeight;
        int _footerHeight;
        int _fontKey = -1;
        float _factor = 1f;
        int _scroll;
        int _maxScroll;
        Rectangle _contentBounds;
        Rectangle _titleBounds;
        Rectangle _noteBounds;
        string _note = "";
        bool _editingNote;
        TextBox _noteEditor;
        Point _pressAt;
        bool _pressTitle;
        bool _showAllUnknown;
        bool _growUnknown;
        int _heightBeforeGrow = -1;
        bool _sizedBeforeGrow;
        string _editingKey;
        TextBox _editor;
        Color Paper;
        Color Band;
        Color Ink;
        Color Muted;
        Color Line;

        internal int FixedDpi { get; set; }

        internal StickyForm(WindowSettings settings, bool persist, string note = null) {
            _settings = settings ?? WindowSettings.CreateDefault();
            _persist = persist;
            _fixedNote = note != null;
            _anchored = !_settings.hasPosition;
            _collapsed = _settings.collapsed;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = true;
            TopMost = _settings.topMost;
            Opacity = _settings.opacity >= 0.55 ? _settings.opacity : 0.88;
            ApplyPalette();
            BackColor = Paper;
            Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Regular, GraphicsUnit.Point);
            Text = "Tiny";
            ClientSize = new Size(480, 360);
            if (_settings.hasPosition) Location = new Point(_settings.x, _settings.y);
            _note = _fixedNote ? SharedNote.Clean(note) : SharedNote.Load();
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            UpdateStyles();
            _menu.Opening += delegate { RebuildMenu(); };
            if (_persist) {
                EnsureChrome();
                _tray = new NotifyIcon();
                _tray.Icon = _trayIcon;
                _tray.Visible = true;
                _tray.Text = "Tiny 服务便利贴";
                _tray.ContextMenuStrip = _menu;
                _tray.DoubleClick += delegate { ToggleCollapsed(); };
                _scanTimer.Interval = 5000;
                _scanTimer.Tick += delegate { StartScan(); };
                _saveTimer.Interval = 600;
                _saveTimer.Tick += delegate { Persist(); };
                _notifier = new Notifier();
                _notifier.Failed += delegate(string title, string text) {
                    try {
                        BeginInvoke(new Action(delegate {
                            if (_tray != null) _tray.ShowBalloonTip(8000, title, text, ToolTipIcon.Warning);
                        }));
                    } catch (InvalidOperationException) {
                    }
                };
            }
        }

        internal void ShowAllUnknown() {
            _showAllUnknown = true;
        }

        internal void SetBoard(Board board) {
            if (_persist) {
                TrackStates(board);
                try {
                    _notifier.OnBoard(board);
                } catch (Exception ex) {
                    Program.Log(ex);
                }
                if (_notifyForm != null) _notifyForm.UpdateBoard(board);
            }
            _board = board;
            if (!_editingNote && !_fixedNote) _note = SharedNote.Load();
            if (!IsHandleCreated) {
                IntPtr handle = Handle;
                if (handle == IntPtr.Zero) return;
            }
            Relayout();
            UpdateTray();
        }

        internal void Render(Graphics graphics) {
            int width = ClientSize.Width;
            int height = ClientSize.Height;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.Clear(Paper);
            using (var band = new SolidBrush(Band)) {
                graphics.FillRectangle(band, 0, 0, width, _headerHeight);
                if (_footerHeight > 0)
                    graphics.FillRectangle(band, 0, height - _footerHeight, width, _footerHeight);
            }
            using (var pen = new Pen(Line)) {
                graphics.DrawRectangle(pen, 0, 0, width - 1, height - 1);
                if (_headerHeight > 0)
                    graphics.DrawLine(pen, 0, _headerHeight - 1, width, _headerHeight - 1);
                if (_footerHeight > 0)
                    graphics.DrawLine(pen, 0, height - _footerHeight, width, height - _footerHeight);
            }
            DrawLayer(graphics, Layer.Header);
            if (_contentBounds.Width > 0 && _contentBounds.Height > 0) {
                graphics.SetClip(_contentBounds);
                DrawLayer(graphics, Layer.Content);
                graphics.ResetClip();
                DrawScrollbar(graphics, width);
            }
            DrawLayer(graphics, Layer.Footer);
            int grip = Math.Max(4, Ui(5));
            using (var pen = new Pen(Muted, Math.Max(1, Ui(1)))) {
                for (int i = 1; i <= 3; i++) {
                    int offset = grip * i;
                    graphics.DrawLine(pen, width - offset - Ui(4), height - Ui(6), width - Ui(6), height - offset - Ui(4));
                }
            }
        }

        void DrawLayer(Graphics graphics, Layer layer) {
            foreach (DrawOp op in _ops) {
                if (op.Layer != layer) continue;
                switch (op.Kind) {
                    case OpKind.Text:
                        TextRenderer.DrawText(graphics, op.Text, op.Font, op.Bounds, op.Color,
                            op.Flags | TextFormatFlags.PreserveGraphicsClipping);
                        break;
                    case OpKind.Dot:
                        using (var brush = new SolidBrush(op.Color))
                            graphics.FillEllipse(brush, op.Bounds);
                        break;
                    case OpKind.Box:
                        Gfx.FillBox(graphics, op.Bounds, op.Radius, op.Color, op.Border);
                        break;
                    case OpKind.Line:
                        using (var pen = new Pen(op.Color))
                            graphics.DrawLine(pen, op.Bounds.Left, op.Bounds.Top, op.Bounds.Right, op.Bounds.Top);
                        break;
                }
            }
        }

        void DrawScrollbar(Graphics graphics, int width) {
            if (_maxScroll <= 0) return;
            int view = _contentBounds.Height;
            int track = view - Ui(8);
            if (track <= Ui(16)) return;
            int thumb = Math.Max(Ui(24), (int)((long)track * view / (view + _maxScroll)));
            if (thumb > track) thumb = track;
            int top = _contentBounds.Top + Ui(4) + (int)((long)(track - thumb) * _scroll / _maxScroll);
            int thumbW = Math.Max(4, Ui(5));
            var bounds = new Rectangle(width - Ui(5) - thumbW, top, thumbW, thumb);
            Gfx.FillBox(graphics, bounds, thumbW / 2, Color.FromArgb(190, Muted), Color.Empty);
        }

        protected override CreateParams CreateParams {
            get {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000;
                return cp;
            }
        }

        protected override void WndProc(ref Message m) {
            const int wmNcHitTest = 0x84;
            const int wmExitSizeMove = 0x232;
            if (m.Msg == wmExitSizeMove && _ready && _persist) Persist();
            if (m.Msg == wmNcHitTest && !_settings.clickThrough) {
                base.WndProc(ref m);
                if (m.Result == (IntPtr)1) m.Result = HitTestEdge(m.LParam);
                return;
            }
            base.WndProc(ref m);
        }

        IntPtr HitTestEdge(IntPtr lParam) {
            int packed = lParam.ToInt32();
            var screen = new Point((short)(packed & 0xFFFF), (short)((packed >> 16) & 0xFFFF));
            Point p = PointToClient(screen);
            int grip = Math.Max(8, Scale(10));
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            bool left = p.X <= grip;
            bool right = p.X >= w - grip;
            bool top = p.Y <= grip;
            bool bottom = p.Y >= h - grip;
            if (top && left) return (IntPtr)13;
            if (top && right) return (IntPtr)14;
            if (bottom && left) return (IntPtr)16;
            if (bottom && right) return (IntPtr)17;
            if (left) return (IntPtr)10;
            if (right) return (IntPtr)11;
            if (top) return (IntPtr)12;
            if (bottom) return (IntPtr)15;
            return (IntPtr)1;
        }

        protected override void OnResize(EventArgs e) {
            base.OnResize(e);
            if (_inLayout || !_ready) return;
            if (_collapsed && ClientSize.Height > _headerHeight + Scale(16)) {
                _collapsed = false;
                _settings.collapsed = false;
            }
            _settings.hasSize = true;
            _settings.width = ClientSize.Width;
            if (!_collapsed) {
                _settings.height = ClientSize.Height;
                _heightBeforeGrow = -1;
            }
            Relayout();
        }

        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            try {
                int preference = 2;
                DwmSetWindowAttribute(Handle, 33, ref preference, sizeof(int));
            } catch {
            }
            ApplyClickThrough();
        }

        protected override void OnLoad(EventArgs e) {
            base.OnLoad(e);
            Relayout();
            if (_anchored) PlaceBottomRight();
            else KeepVisible();
            _ready = true;
        }

        protected override void OnShown(EventArgs e) {
            base.OnShown(e);
            if (!_persist) return;
            _scanTimer.Start();
            StartScan();
        }

        protected override void OnPaintBackground(PaintEventArgs e) {
        }

        protected override void OnPaint(PaintEventArgs e) {
            Render(e.Graphics);
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e) {
            base.OnDpiChanged(e);
            DisposeFonts();
            Relayout();
        }

        protected override void OnDeactivate(EventArgs e) {
            base.OnDeactivate(e);
            CancelEdit();
            CancelNote();
        }

        protected override void OnMouseDown(MouseEventArgs e) {
            CancelEdit();
            CancelNote();
            if (e.Button == MouseButtons.Left) {
                _pressAt = e.Location;
                _pressTitle = _titleBounds.Contains(e.Location);
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e) {
            if (_noteBounds.Contains(e.Location)) Cursor = Cursors.IBeam;
            else if (HitAt(e.Location) != null) Cursor = Cursors.Hand;
            else Cursor = _titleBounds.Contains(e.Location) ? Cursors.SizeAll : Cursors.Default;
            if (_pressTitle && e.Button == MouseButtons.Left) {
                int dx = Math.Abs(e.X - _pressAt.X);
                int dy = Math.Abs(e.Y - _pressAt.Y);
                if (dx + dy > 4) {
                    _pressTitle = false;
                    ReleaseCapture();
                    SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero);
                }
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e) {
            bool dragged = Math.Abs(e.X - _pressAt.X) + Math.Abs(e.Y - _pressAt.Y) > 4;
            _pressTitle = false;
            if (e.Button == MouseButtons.Right) _menu.Show(this, e.Location);
            else if (e.Button == MouseButtons.Left && !dragged) ActivateHit(e.Location);
            base.OnMouseUp(e);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e) {
            if (e.Button == MouseButtons.Left && _noteBounds.Contains(e.Location)) BeginNoteEdit();
            else if (e.Button == MouseButtons.Left && _titleBounds.Contains(e.Location)) ToggleCollapsed();
            base.OnMouseDoubleClick(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e) {
            base.OnMouseWheel(e);
            if (_collapsed || _maxScroll <= 0) return;
            int step = Ui(32) * 3;
            int next = Math.Max(0, Math.Min(_maxScroll, _scroll - e.Delta * step / 120));
            if (next == _scroll) return;
            _scroll = next;
            CancelEdit();
            Relayout();
        }

        protected override void OnLocationChanged(EventArgs e) {
            base.OnLocationChanged(e);
            if (_suppress || !_ready || !_persist) return;
            _anchored = false;
            _settings.hasPosition = true;
            _settings.x = Left;
            _settings.y = Top;
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e) {
            _scanTimer.Stop();
            if (_ready) Persist();
            if (_notifier != null) {
                _notifier.Dispose();
                _notifier = null;
            }
            if (_tray != null) {
                _tray.Visible = false;
                _tray.Dispose();
                _tray = null;
            }
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing) {
            if (disposing) {
                _scanTimer.Dispose();
                _saveTimer.Dispose();
                _menu.Dispose();
                DisposeFonts();
                if (_icon != null) _icon.Dispose();
                if (_trayIcon != null) _trayIcon.Dispose();
            }
            base.Dispose(disposing);
        }

        void StartScan() {
            if (_scanning) return;
            _scanning = true;
            System.Threading.Tasks.Task.Run(delegate {
                Board board;
                try {
                    board = BoardBuilder.Build(_health);
                } catch (Exception ex) {
                    Program.Log(ex);
                    board = new Board();
                    board.ScanFailed = true;
                    board.CatalogError = ex.Message;
                    board.ScannedAt = DateTime.Now;
                }
                try {
                    BeginInvoke(new Action(delegate {
                        _scanning = false;
                        if (IsDisposed) return;
                        SetBoard(board);
                    }));
                } catch (InvalidOperationException) {
                    _scanning = false;
                }
            });
        }

        void Relayout() {
            if (_inLayout) return;
            _inLayout = true;
            try {
                if (!LayoutPass()) LayoutPass();
                PlaceEditor();
                PlaceNoteEditor();
                Invalidate();
            } finally {
                _inLayout = false;
            }
        }

        // Returns false when the scroll offset had to be pulled back, so the caller lays out once more.
        bool LayoutPass() {
            _hits.Clear();
            _ops.Clear();
            int width = TargetWidth();
            float factor = width / (float)Math.Max(1, Scale(480));
            if (factor < 0.55f) factor = 0.55f;
            if (factor > 2.4f) factor = 2.4f;
            _factor = (float)Math.Round(factor * 20f) / 20f;
            EnsureFonts();
            int pad = Ui(18);
            int titleH = Math.Max(_titleFont.Height, Ui(28));
            int bodyH = Math.Max(_bodyFont.Height, Ui(22));
            int smallH = Math.Max(_smallFont.Height, Ui(18));
            int row = bodyH + Ui(6);
            int noteH = Math.Max(_bodyFont.Height, Ui(24));
            int header = Ui(8) + titleH + Ui(4) + noteH + Ui(8);
            _headerHeight = header;
            _footerHeight = _collapsed ? 0 : smallH + Ui(10);
            int edge = Ui(10);
            int titleRow = Math.Max(1, Ui(8) + titleH);
            _titleBounds = new Rectangle(edge, edge, Math.Max(1, width - edge * 2), Math.Max(1, titleRow - edge));
            _noteBounds = new Rectangle(pad, Ui(8) + titleH + Ui(2), Math.Max(1, width - pad * 2), noteH);
            AddHeader(width, pad, titleH);

            int y = header + Ui(10) - _scroll;
            if (!_collapsed) {
                if (_board != null && !string.IsNullOrEmpty(_board.CatalogError)) {
                    Size size = TextRenderer.MeasureText(_board.CatalogError, _smallFont, new Size(width - pad * 2, 0), WrapText);
                    int errorH = Math.Max(size.Height, smallH);
                    AddText(Layer.Content, _board.CatalogError, _smallFont, Bad, new Rectangle(pad, y, width - pad * 2, errorH), WrapText);
                    y += errorH + Ui(8);
                }
                if (_board == null) {
                    AddText(Layer.Content, "正在检测本机端口…", _bodyFont, Muted, new Rectangle(pad, y, width - pad * 2, row), LeftText);
                    y += row;
                } else {
                    foreach (ServiceView service in Ordered(_board.Services))
                        y = DrawService(service, pad, y, width, row);
                    y = DrawUnknown(pad, y, width, smallH);
                }
            }

            int contentEnd = y + _scroll + Ui(4);
            int needed = _collapsed ? header : contentEnd + _footerHeight;
            int height = header;
            if (!_collapsed) {
                height = _settings.hasSize ? TargetHeight() : Math.Max(header + _footerHeight, needed);
                if (_growUnknown && height < needed) {
                    int max = WorkingSize().Height - Scale(24);
                    height = max >= Scale(220) && needed > max ? max : needed;
                    _settings.hasSize = true;
                    _settings.width = width;
                    _settings.height = height;
                }
                if (!_settings.hasSize) {
                    int max = WorkingSize().Height - Scale(24);
                    if (max >= Scale(220) && height > max) height = max;
                }
            }
            _growUnknown = false;
            Size minimum = new Size(Scale(300), _collapsed ? Math.Max(1, header) : Scale(220));
            if (MinimumSize != minimum) MinimumSize = minimum;
            if (ClientSize.Width != width || ClientSize.Height != height)
                ClientSize = new Size(width, height);
            if (_ready && _persist && _anchored) PlaceBottomRight();
            else if (_ready && _persist) KeepFullyVisible();

            height = ClientSize.Height;
            int viewBottom = height - _footerHeight;
            _contentBounds = _collapsed
                ? Rectangle.Empty
                : new Rectangle(1, header, Math.Max(0, width - 2), Math.Max(0, viewBottom - header));
            _maxScroll = _collapsed ? 0 : Math.Max(0, contentEnd - viewBottom);
            if (_scroll > _maxScroll) {
                _scroll = _maxScroll;
                return false;
            }
            if (!_collapsed) AddFooter(width, height);
            return true;
        }

        void AddHeader(int width, int pad, int titleH) {
            int top = Ui(8);
            int titleW = Measure("Tiny", _titleFont).Width + Ui(2);
            AddText(Layer.Header, "Tiny", _titleFont, Ink, new Rectangle(pad, top, titleW, titleH), LeftText);
            int clockW = Ui(84);
            string clock = _board == null ? "" : _board.ScannedAt.ToString("HH:mm:ss");
            AddText(Layer.Header, clock, _smallFont, Muted, new Rectangle(width - pad - clockW, top, clockW, titleH), RightText);

            string status;
            Color color;
            Overall(_board, out status, out color);
            int dot = Ui(8);
            int inner = Ui(9);
            int pillH = Math.Max(_smallBoldFont.Height, Ui(18)) + Ui(4);
            int pillX = pad + titleW + Ui(10);
            int pillW = inner + dot + Ui(6) + Measure(status, _smallBoldFont).Width + inner;
            int room = width - pad - clockW - Ui(8) - pillX;
            if (pillW > room) pillW = room;
            if (pillW >= inner * 2 + dot + Ui(20)) {
                int pillY = top + (titleH - pillH) / 2;
                AddBox(Layer.Header, new Rectangle(pillX, pillY, pillW, pillH), Gfx.Blend(color, Paper, 0.14f), Gfx.Blend(color, Paper, 0.35f), pillH / 2);
                AddDot(Layer.Header, color, new Rectangle(pillX + inner, pillY + (pillH - dot) / 2, dot, dot));
                int textX = pillX + inner + dot + Ui(6);
                AddText(Layer.Header, status, _smallBoldFont, color,
                    new Rectangle(textX, pillY, Math.Max(1, pillX + pillW - inner + Ui(2) - textX), pillH), LeftText);
            }

            string noteText;
            Color noteColor;
            Font noteFont;
            if (!string.IsNullOrEmpty(_note)) {
                noteText = _note;
                noteColor = Ink;
                noteFont = _boldFont;
            } else if (_collapsed) {
                noteText = Summary(_board);
                noteColor = Muted;
                noteFont = _smallFont;
            } else {
                noteText = "双击写提醒";
                noteColor = Muted;
                noteFont = _smallFont;
            }
            AddText(Layer.Header, noteText, noteFont, noteColor, _noteBounds, LeftText);
        }

        void AddFooter(int width, int height) {
            if (_board == null) return;
            string source = string.IsNullOrEmpty(_board.CatalogPath) ? "内置清单" : _board.CatalogPath;
            var bounds = new Rectangle(Ui(18), height - _footerHeight, Math.Max(1, width - Ui(18) - Ui(36)), _footerHeight);
            AddText(Layer.Footer, "清单  " + source, _smallFont, Muted, bounds, PathText);
        }

        int DrawService(ServiceView service, int pad, int y, int width, int row) {
            bool ok = service.State == RunState.Up;
            Color stateColor = ColorFor(service.State);
            int tintAt = _ops.Count;
            int top = y;
            int dot = Ui(10);
            AddDot(Layer.Content, stateColor, new Rectangle(pad, y + Math.Max(0, (row - dot) / 2), dot, dot));
            int nameX = pad + Ui(18);
            string state = StateLabel(service, true);
            int stateW = Math.Min(Measure(state, _bodyFont).Width + Ui(4), Math.Max(Ui(60), (width - nameX - pad) / 2));
            int stateX = width - pad - stateW;
            int nameW = Math.Min(Measure(service.Name, _boldFont).Width + Ui(2), Math.Max(Ui(40), stateX - Ui(10) - nameX));
            AddText(Layer.Content, service.Name ?? "", _boldFont, Ink, new Rectangle(nameX, y, nameW, row), LeftText);
            AddText(Layer.Content, state, _bodyFont, stateColor, new Rectangle(stateX, y, stateW, row), RightText);

            int chipH = Math.Max(_smallFont.Height, Ui(18)) + Ui(4);
            int lineY = y;
            int x = nameX + nameW + Ui(10);
            int limit = stateX - Ui(10);
            bool firstLine = true;
            if (service.Ports.Count == 0 && !string.IsNullOrEmpty(service.Process)) {
                lineY += row;
                AddText(Layer.Content, "进程 " + service.Process + " 没有在监听", _smallFont, Muted,
                    new Rectangle(nameX, lineY, Math.Max(1, width - pad - nameX), row), LeftText);
            }
            foreach (PortView port in service.Ports) {
                int chipW = ChipWidth(port);
                if (x + chipW > limit && (firstLine || x > nameX)) {
                    lineY += row;
                    x = nameX;
                    limit = width - pad;
                    firstLine = false;
                }
                if (chipW > limit - x) chipW = Math.Max(Ui(40), limit - x);
                DrawChip(port, new Rectangle(x, lineY + (row - chipH) / 2, chipW, chipH));
                x += chipW + Ui(6);
            }
            int bottom = lineY + row;
            if (!ok) {
                var tint = new Rectangle(pad - Ui(8), top - Ui(3), width - pad * 2 + Ui(16), bottom - top + Ui(6));
                _ops.Insert(tintAt, Box(Layer.Content, tint, Gfx.Blend(stateColor, Paper, 0.09f), Gfx.Blend(stateColor, Paper, 0.28f), Ui(6)));
            }
            return bottom + Ui(8);
        }

        int ChipWidth(PortView port) {
            int width = Ui(8) + Measure(port.Port.ToString(), _smallBoldFont).Width + Ui(8);
            string label = ChipLabel(port);
            if (label.Length > 0) width += Ui(3) + Measure(label, _smallFont).Width;
            return width;
        }

        void DrawChip(PortView port, Rectangle bounds) {
            bool up = port.Listening;
            Color fill = up ? Gfx.Blend(Band, Paper, 0.55f) : Gfx.Blend(Bad, Paper, 0.12f);
            Color border = up ? Line : Gfx.Blend(Bad, Paper, 0.45f);
            AddBox(Layer.Content, bounds, fill, border, bounds.Height / 2);
            string number = port.Port.ToString();
            int x = bounds.X + Ui(8);
            int numberW = Measure(number, _smallBoldFont).Width;
            AddText(Layer.Content, number, _smallBoldFont, up ? Ink : Bad, new Rectangle(x, bounds.Y, numberW + Ui(1), bounds.Height), LeftText);
            string label = ChipLabel(port);
            if (label.Length == 0) return;
            x += numberW + Ui(3);
            AddText(Layer.Content, label, _smallFont, up ? Muted : Bad,
                new Rectangle(x, bounds.Y, Math.Max(1, bounds.Right - Ui(6) - x), bounds.Height), LeftText);
        }

        static string ChipLabel(PortView port) {
            string label = port.Label ?? "";
            if (!port.Listening) label = label.Length > 0 ? label + " 未监听" : "未监听";
            return label;
        }

        int DrawUnknown(int pad, int y, int width, int smallH) {
            List<UnknownGroup> groups = _board.UnknownGroups;
            if (groups.Count == 0) return y;
            int line = smallH + Ui(8);
            AddLine(Layer.Content, Line, pad, width - pad, y + Ui(2));
            y += Ui(10);
            AddText(Layer.Content, "未登记", _smallBoldFont, Muted, new Rectangle(pad, y, width / 2 - pad, line), LeftText);
            AddText(Layer.Content, "点击改名，回车保存", _smallFont, Muted, new Rectangle(width / 2, y, width / 2 - pad, line), RightText);
            y += line;

            int folded = Math.Min(UnknownPreview, groups.Count(group => !group.LoopbackOnly));
            List<UnknownGroup> shown = _showAllUnknown
                ? groups
                : groups.Where(group => !group.LoopbackOnly).Take(UnknownPreview).ToList();
            foreach (UnknownGroup group in shown) {
                string who = group.Name.StartsWith("pid ") ? "进程 " + group.Name.Substring(4) : group.Name;
                int nameW = Math.Min(Measure(who, _smallBoldFont).Width + Ui(12), Math.Max(Ui(80), (width - pad * 2) / 2));
                AddText(Layer.Content, who, _smallBoldFont, Ink, new Rectangle(pad, y, nameW, line), LeftText);
                int x = pad + nameW;
                int tagW = group.LoopbackOnly ? Measure("仅本机", _smallFont).Width + Ui(14) : 0;
                string ports = group.PortText();
                int portsW = Math.Min(Measure(ports, _smallFont).Width + Ui(2), Math.Max(Ui(30), width - pad - x - (tagW > 0 ? tagW + Ui(8) : 0)));
                AddText(Layer.Content, ports, _smallFont, Muted, new Rectangle(x, y, portsW, line), LeftText);
                if (tagW > 0) {
                    int tagH = smallH + Ui(2);
                    var tag = new Rectangle(x + portsW + Ui(8), y + (line - tagH) / 2, tagW, tagH);
                    AddBox(Layer.Content, tag, Color.Empty, Line, tagH / 2);
                    AddText(Layer.Content, "仅本机", _smallFont, Muted, tag, CenterText);
                }
                var rowBounds = new Rectangle(pad, y, width - pad * 2, line);
                var editorBounds = new Rectangle(pad, y, Math.Max(nameW, Ui(140)), line);
                _hits.Add(new RowHit { Kind = "edit", Bounds = rowBounds, EditorBounds = editorBounds, Group = group });
                y += line;
            }

            if (groups.Count > folded) {
                string more;
                if (_showAllUnknown) {
                    more = "收起";
                } else {
                    int rest = groups.Count - shown.Count;
                    int local = groups.Count(group => group.LoopbackOnly);
                    if (local == rest) more = "另有 " + rest + " 个程序只监听本机";
                    else if (local == 0) more = "还有 " + rest + " 个程序";
                    else more = "还有 " + rest + " 个程序，其中 " + local + " 个只监听本机";
                }
                var moreBounds = new Rectangle(pad, y, Math.Min(width - pad * 2, Measure(more, _smallFont).Width + Ui(24)), line);
                AddText(Layer.Content, more, _smallFont, Muted, moreBounds, LeftText);
                _hits.Add(new RowHit { Kind = "more", Bounds = moreBounds });
                y += line;
            }
            return y;
        }

        static List<ServiceView> Ordered(List<ServiceView> services) {
            return services.Where(service => service.State != RunState.Up)
                .Concat(services.Where(service => service.State == RunState.Up))
                .ToList();
        }

        void TrackStates(Board board) {
            if (board == null || board.ScanFailed) return;
            var changes = new List<string>();
            bool worse = false;
            var seen = new HashSet<string>();
            foreach (ServiceView service in board.Services) {
                string key = service.Name ?? "";
                if (!seen.Add(key)) continue;
                StateMemory memory;
                if (!_history.TryGetValue(key, out memory)) {
                    _history[key] = new StateMemory { State = service.State };
                    continue;
                }
                if (memory.State != service.State) {
                    if (service.State == RunState.Up) {
                        changes.Add(service.Name + " 恢复正常");
                    } else {
                        changes.Add(service.Name + " " + StateLabel(service, false));
                        worse = true;
                    }
                    memory.State = service.State;
                    memory.Since = board.ScannedAt;
                }
                service.Since = memory.Since;
            }
            foreach (string gone in _history.Keys.Where(key => !seen.Contains(key)).ToList())
                _history.Remove(gone);
            if (_baseline && changes.Count > 0) Notify(changes, worse, board.ScannedAt);
            _baseline = true;
        }

        void Notify(List<string> changes, bool worse, DateTime at) {
            if (_tray == null) return;
            string title = changes.Count == 1 ? changes[0] : changes.Count + " 个服务状态变了";
            string text = changes.Count == 1 ? at.ToString("HH:mm:ss") + " 检测到" : string.Join("\n", changes);
            _tray.ShowBalloonTip(5000, title, text, worse ? ToolTipIcon.Warning : ToolTipIcon.Info);
        }

        void RebuildMenu() {
            while (_menu.Items.Count > 0) {
                ToolStripItem item = _menu.Items[0];
                _menu.Items.RemoveAt(0);
                item.Dispose();
            }
            _menu.Items.Add(Item("刷新", delegate { StartScan(); }));
            _menu.Items.Add(CheckItem("置顶", TopMost, delegate {
                TopMost = !TopMost;
                _settings.topMost = TopMost;
                Persist();
            }));
            _menu.Items.Add(CheckItem("穿透点击", _settings.clickThrough, delegate { ToggleClickThrough(); }));
            _menu.Items.Add(CheckItem(_collapsed ? "展开" : "收起", _collapsed, delegate { ToggleCollapsed(); }));

            var colors = new ToolStripMenuItem("颜色");
            colors.DropDownItems.Add(ThemeItem("暖黄", "yellow"));
            colors.DropDownItems.Add(ThemeItem("薄荷", "mint"));
            colors.DropDownItems.Add(ThemeItem("天蓝", "sky"));
            colors.DropDownItems.Add(ThemeItem("淡紫", "lilac"));
            colors.DropDownItems.Add(ThemeItem("浅粉", "blush"));
            colors.DropDownItems.Add(ThemeItem("米白", "sand"));
            _menu.Items.Add(colors);

            var opacity = new ToolStripMenuItem("透明度");
            opacity.DropDownItems.Add(OpacityItem("100%", 1));
            opacity.DropDownItems.Add(OpacityItem("88%", 0.88));
            opacity.DropDownItems.Add(OpacityItem("75%", 0.75));
            _menu.Items.Add(opacity);

            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(Item("编辑服务清单", EditCatalog));
            if (_notifier != null) {
                var notify = new ToolStripMenuItem("异常通知");
                notify.DropDownItems.Add(Item("通知设置…", ShowNotifySettings));
                ToolStripMenuItem test = Item("发送测试通知", SendTestNotice);
                test.Enabled = _notifier.Config.AnyChannel;
                notify.DropDownItems.Add(test);
                notify.DropDownItems.Add(new ToolStripSeparator());
                notify.DropDownItems.Add(Note(_notifier.StatusText()));
                _menu.Items.Add(notify);
            }
            _menu.Items.Add(Item("复位到右下角", delegate {
                _anchored = true;
                _settings.hasPosition = false;
                PlaceBottomRight();
                Persist();
            }));
            _menu.Items.Add(CheckItem("登录时启动", StartupShortcut.Exists(), delegate {
                try {
                    StartupShortcut.Enable(!StartupShortcut.Exists());
                } catch (Exception ex) {
                    MessageBox.Show(this, ex.Message, "Tiny", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }));

            string source = _board == null || string.IsNullOrEmpty(_board.CatalogPath) ? "内置清单" : _board.CatalogPath;
            if (source.Length > 52) source = "…" + source.Substring(source.Length - 48);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(Note("清单：" + source));
            _menu.Items.Add(Note("拖标题移动 · 拖边缘改大小 · 双击标题收起 · 滚轮翻看"));
            _menu.Items.Add(Note("版本 " + BuildInfo.Version));
            _menu.Items.Add(Item("退出", delegate { Close(); }));
        }

        static ToolStripMenuItem Note(string text) {
            var item = new ToolStripMenuItem(text);
            item.Enabled = false;
            return item;
        }

        ToolStripMenuItem Item(string text, Action action) {
            var item = new ToolStripMenuItem(text);
            item.Click += delegate { action(); };
            return item;
        }

        ToolStripMenuItem CheckItem(string text, bool on, Action action) {
            ToolStripMenuItem item = Item(text, action);
            item.Checked = on;
            return item;
        }

        ToolStripMenuItem OpacityItem(string text, double value) {
            var item = new ToolStripMenuItem(text);
            item.Checked = Math.Abs(Opacity - value) < 0.02;
            item.Click += delegate { SetOpacity(value); };
            return item;
        }

        ToolStripMenuItem ThemeItem(string text, string id) {
            var item = new ToolStripMenuItem(text);
            item.Checked = string.Equals(PaletteId(), id, StringComparison.OrdinalIgnoreCase);
            item.Click += delegate { SetTheme(id); };
            return item;
        }

        void SetTheme(string id) {
            _settings.theme = id;
            ApplyPalette();
            BackColor = Paper;
            if (_editor != null) {
                _editor.BackColor = Paper;
                _editor.ForeColor = Ink;
            }
            if (_noteEditor != null) {
                _noteEditor.BackColor = Band;
                _noteEditor.ForeColor = Ink;
            }
            Persist();
            Relayout();
        }

        void SetOpacity(double value) {
            Opacity = value;
            _settings.opacity = value;
            ApplyClickThrough();
            Persist();
        }

        void ToggleCollapsed() {
            _collapsed = !_collapsed;
            _settings.collapsed = _collapsed;
            Relayout();
            Persist();
        }

        void ToggleClickThrough() {
            _settings.clickThrough = !_settings.clickThrough;
            ApplyClickThrough();
            if (_settings.clickThrough && !_balloonShown && _tray != null) {
                _balloonShown = true;
                _tray.ShowBalloonTip(2500, "穿透已开启", "鼠标会穿过便利贴。右键托盘图标可以关掉。", ToolTipIcon.Info);
            }
            Persist();
        }

        void EditCatalog() {
            try {
                string path = _board != null ? _board.CatalogPath : null;
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) {
                    path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "services.json");
                    if (!File.Exists(path))
                        File.WriteAllText(path, Catalog.EmbeddedText(), new UTF8Encoding(true));
                }
                Process.Start(new ProcessStartInfo {
                    FileName = "notepad.exe",
                    Arguments = "\"" + path + "\"",
                    UseShellExecute = true
                });
            } catch (Exception ex) {
                MessageBox.Show(this, ex.Message, "Tiny", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        void ShowNotifySettings() {
            if (_notifyForm != null && !_notifyForm.IsDisposed) {
                if (_notifyForm.WindowState == FormWindowState.Minimized) _notifyForm.WindowState = FormWindowState.Normal;
                _notifyForm.Activate();
                return;
            }
            _notifier.Reload();
            _notifyForm = new NotifyForm(_notifier.Config.Clone(), _notifier.ConfigPath, _notifier.ConfigError, _board, _notifier);
            if (_icon != null) _notifyForm.Icon = _icon;
            _notifyForm.Saved += delegate {
                _notifier.Reload();
                StartScan();
            };
            _notifyForm.FormClosed += delegate { _notifyForm = null; };
            _notifyForm.Show(this);
        }

        void SendTestNotice() {
            NotifyConfig config = _notifier.Config.Clone();
            List<string> names = _board == null ? new List<string>()
                : _board.Services.Where(service => service.Notify).Select(service => service.Name).ToList();
            System.Threading.Tasks.Task.Run(delegate {
                List<KeyValuePair<string, SendResult>> results = Notifier.SendTest(config, names);
                bool ok = results.All(result => result.Value.Ok);
                string text = string.Join("\n", results.Select(result => result.Key + "：" + (result.Value.Ok ? "已送达" : result.Value.Error)));
                try {
                    BeginInvoke(new Action(delegate {
                        if (_tray != null)
                            _tray.ShowBalloonTip(6000, ok ? "测试通知已送达" : "测试通知没有全部送达", text, ok ? ToolTipIcon.Info : ToolTipIcon.Warning);
                    }));
                } catch (InvalidOperationException) {
                }
            });
        }

        void ApplyClickThrough() {
            if (!IsHandleCreated) return;
            const int styleIndex = -20;
            const int layered = 0x80000;
            const int transparent = 0x20;
            if (IntPtr.Size == 8) {
                long style = GetWindowLongPtr(Handle, styleIndex).ToInt64();
                if (_settings.clickThrough) style |= layered | transparent;
                else style &= ~transparent;
                SetWindowLongPtr(Handle, styleIndex, new IntPtr(style));
            } else {
                int style = GetWindowLong(Handle, styleIndex);
                if (_settings.clickThrough) style |= layered | transparent;
                else style &= ~transparent;
                SetWindowLong(Handle, styleIndex, style);
            }
        }

        void PlaceBottomRight() {
            Screen screen = IsHandleCreated ? Screen.FromControl(this) : Screen.PrimaryScreen;
            Rectangle area = screen.WorkingArea;
            _suppress = true;
            Location = new Point(area.Right - Width - Scale(18), area.Bottom - Height - Scale(18));
            _suppress = false;
        }

        void KeepVisible() {
            if (!IsHandleCreated) return;
            Rectangle area = Screen.FromControl(this).WorkingArea;
            if (!area.IntersectsWith(Bounds)) PlaceBottomRight();
        }

        void KeepFullyVisible() {
            if (!IsHandleCreated) return;
            Rectangle area = Screen.FromControl(this).WorkingArea;
            int x = Math.Max(area.Left, Math.Min(Left, area.Right - Width));
            int y = Math.Max(area.Top, Math.Min(Top, area.Bottom - Height));
            if (x == Left && y == Top) return;
            _suppress = true;
            Location = new Point(x, y);
            _suppress = false;
            _settings.x = x;
            _settings.y = y;
            _settings.hasPosition = true;
            Persist();
        }

        void Persist() {
            if (!_persist) return;
            _saveTimer.Stop();
            SettingsStore.Save(_settings);
        }

        void UpdateTray() {
            if (_tray == null || _board == null) return;
            int up;
            int bad;
            Count(_board, out up, out bad);
            string text = _board.ScanFailed ? "端口扫描失败" : "正常 " + up + "，异常 " + bad;
            if (_board.UnknownGroups.Count > 0) text += "，未登记 " + _board.UnknownGroups.Count;
            if (text.Length > 63) text = text.Substring(0, 63);
            _tray.Text = text;

            Color status = Color.Empty;
            if (_board.ScanFailed || _board.Services.Count > 0) {
                string label;
                Overall(_board, out label, out status);
            }
            if (_iconStatusSet && status == _iconStatus) return;
            _iconStatusSet = true;
            _iconStatus = status;
            ApplyIcons(status);
        }

        void EnsureChrome() {
            if (_icon != null) return;
            ApplyIcons(Color.Empty);
        }

        void ApplyIcons(Color status) {
            Icon window = IconArt.MakeIcon(32, status);
            Icon tray = IconArt.MakeIcon(Math.Max(16, SystemInformation.SmallIconSize.Width), status);
            Icon oldWindow = _icon;
            Icon oldTray = _trayIcon;
            _icon = window;
            _trayIcon = tray;
            Icon = window;
            if (_tray != null) _tray.Icon = tray;
            if (oldWindow != null) oldWindow.Dispose();
            if (oldTray != null) oldTray.Dispose();
        }

        void EnsureFonts() {
            int key = (int)Math.Round(_factor * 1000) + Dpi;
            if (_titleFont != null && _fontKey == key) return;
            DisposeFonts();
            _fontKey = key;
            _titleFont = MakeFont(24f * _factor, FontStyle.Bold);
            _bodyFont = MakeFont(18f * _factor, FontStyle.Regular);
            _boldFont = MakeFont(18f * _factor, FontStyle.Bold);
            _smallFont = MakeFont(15f * _factor, FontStyle.Regular);
            _smallBoldFont = MakeFont(15f * _factor, FontStyle.Bold);
            if (_editor != null) _editor.Font = _smallFont;
            if (_noteEditor != null) _noteEditor.Font = _boldFont;
        }

        Font MakeFont(float pixels, FontStyle style) {
            return new Font("Microsoft YaHei UI", pixels * Dpi / 96f, style, GraphicsUnit.Pixel);
        }

        void DisposeFonts() {
            if (_titleFont != null) _titleFont.Dispose();
            if (_bodyFont != null) _bodyFont.Dispose();
            if (_boldFont != null) _boldFont.Dispose();
            if (_smallFont != null) _smallFont.Dispose();
            if (_smallBoldFont != null) _smallBoldFont.Dispose();
            _titleFont = null;
            _bodyFont = null;
            _boldFont = null;
            _smallFont = null;
            _smallBoldFont = null;
        }

        void AddText(Layer layer, string text, Font font, Color color, Rectangle bounds, TextFormatFlags flags) {
            _ops.Add(new DrawOp { Kind = OpKind.Text, Layer = layer, Text = text ?? "", Font = font, Color = color, Bounds = bounds, Flags = flags });
        }

        void AddDot(Layer layer, Color color, Rectangle bounds) {
            _ops.Add(new DrawOp { Kind = OpKind.Dot, Layer = layer, Color = color, Bounds = bounds });
        }

        void AddBox(Layer layer, Rectangle bounds, Color fill, Color border, int radius) {
            _ops.Add(Box(layer, bounds, fill, border, radius));
        }

        static DrawOp Box(Layer layer, Rectangle bounds, Color fill, Color border, int radius) {
            return new DrawOp { Kind = OpKind.Box, Layer = layer, Bounds = bounds, Color = fill, Border = border, Radius = radius };
        }

        void AddLine(Layer layer, Color color, int left, int right, int y) {
            _ops.Add(new DrawOp { Kind = OpKind.Line, Layer = layer, Color = color, Bounds = new Rectangle(left, y, Math.Max(0, right - left), 0) });
        }

        static Size Measure(string text, Font font) {
            return TextRenderer.MeasureText(text ?? "", font, new Size(int.MaxValue, int.MaxValue), MeasureFlags);
        }

        int Dpi {
            get {
                if (FixedDpi > 0) return FixedDpi;
                return IsHandleCreated && DeviceDpi > 0 ? DeviceDpi : 96;
            }
        }

        int Scale(int dip) {
            return (int)Math.Round(dip * Dpi / 96.0);
        }

        int Ui(int dip) {
            return (int)Math.Round(dip * Dpi / 96.0 * _factor);
        }

        string PaletteId() {
            string id = _settings.theme;
            if (id == "mint" || id == "sky" || id == "lilac" || id == "blush" || id == "sand" || id == "yellow") return id;
            return "yellow";
        }

        void ApplyPalette() {
            switch (PaletteId()) {
                case "mint":
                    Paper = Color.FromArgb(232, 247, 236);
                    Band = Color.FromArgb(198, 230, 208);
                    Ink = Color.FromArgb(28, 72, 48);
                    Muted = Color.FromArgb(58, 96, 72);
                    Line = Color.FromArgb(168, 206, 180);
                    break;
                case "sky":
                    Paper = Color.FromArgb(232, 244, 252);
                    Band = Color.FromArgb(198, 224, 242);
                    Ink = Color.FromArgb(24, 58, 92);
                    Muted = Color.FromArgb(58, 88, 116);
                    Line = Color.FromArgb(168, 198, 220);
                    break;
                case "lilac":
                    Paper = Color.FromArgb(244, 236, 252);
                    Band = Color.FromArgb(226, 210, 242);
                    Ink = Color.FromArgb(62, 40, 92);
                    Muted = Color.FromArgb(92, 70, 118);
                    Line = Color.FromArgb(204, 184, 224);
                    break;
                case "blush":
                    Paper = Color.FromArgb(255, 238, 242);
                    Band = Color.FromArgb(246, 214, 222);
                    Ink = Color.FromArgb(92, 40, 56);
                    Muted = Color.FromArgb(128, 72, 88);
                    Line = Color.FromArgb(228, 186, 196);
                    break;
                case "sand":
                    Paper = Color.FromArgb(248, 246, 240);
                    Band = Color.FromArgb(232, 226, 212);
                    Ink = Color.FromArgb(58, 50, 40);
                    Muted = Color.FromArgb(96, 84, 68);
                    Line = Color.FromArgb(210, 200, 182);
                    break;
                default:
                    Paper = Color.FromArgb(255, 243, 196);
                    Band = Color.FromArgb(255, 228, 140);
                    Ink = Color.FromArgb(62, 44, 22);
                    Muted = Color.FromArgb(112, 88, 52);
                    Line = Color.FromArgb(224, 195, 106);
                    break;
            }
        }

        RowHit HitAt(Point point) {
            if (!_contentBounds.Contains(point)) return null;
            foreach (RowHit hit in _hits) {
                if (hit.Bounds.Contains(point)) return hit;
            }
            return null;
        }

        void ActivateHit(Point point) {
            RowHit hit = HitAt(point);
            if (hit == null) return;
            if (hit.Kind == "more") {
                if (!_showAllUnknown) {
                    _heightBeforeGrow = ClientSize.Height;
                    _sizedBeforeGrow = _settings.hasSize;
                    _showAllUnknown = true;
                    _growUnknown = true;
                } else {
                    _showAllUnknown = false;
                    if (_heightBeforeGrow > 0) {
                        _settings.height = _heightBeforeGrow;
                        _settings.hasSize = _sizedBeforeGrow;
                    }
                    _heightBeforeGrow = -1;
                }
                Relayout();
                Persist();
                return;
            }
            if (hit.Kind == "edit") BeginEdit(hit);
        }

        void BeginEdit(RowHit hit) {
            if (hit.Group == null) return;
            if (_editor == null) {
                _editor = new TextBox();
                _editor.BorderStyle = BorderStyle.FixedSingle;
                _editor.KeyDown += delegate(object sender, KeyEventArgs e) {
                    if (e.KeyCode == Keys.Enter) {
                        e.SuppressKeyPress = true;
                        CommitEdit();
                    } else if (e.KeyCode == Keys.Escape) {
                        e.SuppressKeyPress = true;
                        CancelEdit();
                    }
                };
                _editor.LostFocus += delegate { CancelEdit(); };
                Controls.Add(_editor);
            }
            _editingKey = hit.Group.Name;
            _editor.Font = _smallFont;
            _editor.BackColor = Paper;
            _editor.ForeColor = Ink;
            _editor.Bounds = hit.EditorBounds;
            _editor.Text = hit.Group.Name.StartsWith("pid ") ? "" : hit.Group.Name;
            _editor.Visible = true;
            _editor.BringToFront();
            _editor.Focus();
            _editor.SelectAll();
        }

        void PlaceEditor() {
            if (_editor == null || !_editor.Visible || string.IsNullOrEmpty(_editingKey)) return;
            foreach (RowHit hit in _hits) {
                if (hit.Kind == "edit" && hit.Group != null && hit.Group.Name == _editingKey) {
                    if (!_contentBounds.IntersectsWith(hit.EditorBounds)) break;
                    _editor.Bounds = hit.EditorBounds;
                    _editor.Font = _smallFont;
                    return;
                }
            }
            CancelEdit();
        }

        void CommitEdit() {
            if (_editor == null || !_editor.Visible) return;
            string name = (_editor.Text ?? "").Trim();
            UnknownGroup group = null;
            foreach (RowHit hit in _hits) {
                if (hit.Kind == "edit" && hit.Group != null && hit.Group.Name == _editingKey) {
                    group = hit.Group;
                    break;
                }
            }
            CancelEdit();
            if (group == null || name.Length == 0) return;
            try {
                string path = _board != null ? _board.CatalogPath : null;
                if (string.IsNullOrEmpty(path))
                    path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "services.json");
                Catalog.Upsert(path, name, group.Name, group.Ports);
            } catch (Exception ex) {
                MessageBox.Show(this, ex.Message, "Tiny", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            StartScan();
        }

        void CancelEdit() {
            _editingKey = null;
            if (_editor == null || !_editor.Visible) return;
            _editor.Visible = false;
        }

        void BeginNoteEdit() {
            CancelEdit();
            if (_noteEditor == null) {
                _noteEditor = new TextBox();
                _noteEditor.BorderStyle = BorderStyle.FixedSingle;
                _noteEditor.KeyDown += delegate(object sender, KeyEventArgs e) {
                    if (e.KeyCode == Keys.Enter) {
                        e.SuppressKeyPress = true;
                        CommitNote();
                    } else if (e.KeyCode == Keys.Escape) {
                        e.SuppressKeyPress = true;
                        CancelNote();
                    }
                };
                _noteEditor.LostFocus += delegate { CancelNote(); };
                Controls.Add(_noteEditor);
            }
            _editingNote = true;
            _noteEditor.Font = _boldFont;
            _noteEditor.BackColor = Band;
            _noteEditor.ForeColor = Ink;
            _noteEditor.Bounds = _noteBounds;
            _noteEditor.Text = _note ?? "";
            _noteEditor.Visible = true;
            _noteEditor.BringToFront();
            _noteEditor.Focus();
            _noteEditor.SelectAll();
        }

        void PlaceNoteEditor() {
            if (_noteEditor == null || !_noteEditor.Visible) return;
            _noteEditor.Bounds = _noteBounds;
            _noteEditor.Font = _boldFont;
            _noteEditor.BackColor = Band;
            _noteEditor.ForeColor = Ink;
        }

        void CommitNote() {
            if (_noteEditor == null || !_noteEditor.Visible) return;
            string text = _noteEditor.Text ?? "";
            try {
                SharedNote.Save(text);
                _note = SharedNote.Load();
            } catch (Exception ex) {
                CancelNote();
                MessageBox.Show(this, ex.Message, "Tiny", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            CancelNote();
            Relayout();
        }

        void CancelNote() {
            _editingNote = false;
            if (_noteEditor == null || !_noteEditor.Visible) return;
            _noteEditor.Visible = false;
        }

        int TargetWidth() {
            int min = Scale(300);
            int chosen = _settings.hasSize ? _settings.width : Scale(480);
            if (chosen < min) chosen = min;
            if (!_settings.hasSize) {
                int max = WorkingSize().Width - Scale(24);
                if (max >= min && chosen > max) chosen = max;
            }
            return chosen;
        }

        int TargetHeight() {
            int min = Scale(220);
            int chosen = _settings.hasSize ? _settings.height : Scale(720);
            if (chosen < min) chosen = min;
            if (!_settings.hasSize) {
                int max = WorkingSize().Height - Scale(24);
                if (max >= min && chosen > max) chosen = max;
            }
            return chosen;
        }

        Size WorkingSize() {
            // Snapshots are never shown, so they should not be cut to the size of this machine's screen.
            if (!_persist) return new Size(1 << 16, 1 << 16);
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            try {
                if (IsHandleCreated) area = Screen.FromControl(this).WorkingArea;
            } catch {
            }
            return new Size(Math.Max(1, area.Width), Math.Max(1, area.Height));
        }

        static void Count(Board board, out int up, out int bad) {
            up = 0;
            bad = 0;
            foreach (ServiceView service in board.Services) {
                if (service.State == RunState.Up) up++;
                else bad++;
            }
        }

        void Overall(Board board, out string text, out Color color) {
            if (board == null) {
                text = "检测中";
                color = Muted;
                return;
            }
            if (board.ScanFailed) {
                text = "扫描失败";
                color = Bad;
                return;
            }
            if (board.Services.Count == 0) {
                text = "没有登记服务";
                color = Muted;
                return;
            }
            int bad = 0;
            bool severe = false;
            foreach (ServiceView service in board.Services) {
                if (service.State == RunState.Up) continue;
                bad++;
                if (service.State != RunState.Partial) severe = true;
            }
            if (bad == 0) {
                text = "全部正常";
                color = Good;
                return;
            }
            text = bad + " 个异常";
            color = severe ? Bad : Warn;
        }

        static string Summary(Board board) {
            if (board == null) return "正在检测…";
            if (board.ScanFailed) return "端口扫描失败";
            int up;
            int bad;
            Count(board, out up, out bad);
            string text = up + " 个正常";
            if (bad > 0) text += " · " + bad + " 个异常";
            if (board.UnknownGroups.Count > 0) text += " · " + board.UnknownGroups.Count + " 个未登记";
            return text;
        }

        static string StateLabel(ServiceView service, bool withSince) {
            string text;
            switch (service.State) {
                case RunState.Up: text = "正常"; break;
                case RunState.Down: text = "未启动"; break;
                case RunState.Partial: text = "部分异常"; break;
                case RunState.Unhealthy: text = "无响应"; break;
                default: text = "未能检测"; break;
            }
            if (service.LocalOnly && service.State != RunState.Down && service.State != RunState.Unknown)
                text += " · 仅本机";
            if (withSince && service.Since.HasValue && service.State != RunState.Up) {
                DateTime since = service.Since.Value;
                text += " · " + since.ToString(since.Date == DateTime.Today ? "HH:mm" : "M-d HH:mm") + " 起";
            }
            return text;
        }

        Color ColorFor(RunState state) {
            switch (state) {
                case RunState.Up: return Good;
                case RunState.Partial: return Warn;
                case RunState.Down:
                case RunState.Unhealthy: return Bad;
                default: return Muted;
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool ReleaseCapture();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        static extern int GetWindowLong(IntPtr hWnd, int index);

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        static extern int SetWindowLong(IntPtr hWnd, int index, int value);

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);

        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
        static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        enum Layer {
            Header,
            Content,
            Footer
        }

        enum OpKind {
            Text,
            Dot,
            Box,
            Line
        }

        sealed class DrawOp {
            public OpKind Kind;
            public Layer Layer;
            public Rectangle Bounds;
            public string Text;
            public Font Font;
            public Color Color;
            public Color Border;
            public TextFormatFlags Flags;
            public int Radius;
        }

        sealed class RowHit {
            public string Kind;
            public Rectangle Bounds;
            public Rectangle EditorBounds;
            public UnknownGroup Group;
        }

        sealed class StateMemory {
            public RunState State;
            public DateTime? Since;
        }
    }
}
