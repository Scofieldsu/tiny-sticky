using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TinySticky {
    // The one settings window: push rules, which services to watch, and the DingTalk / Teams robots.
    // Painted by hand like the sticky; only the text inputs are real TextBoxes laid over the drawn fields.
    internal sealed class NotifyForm : Form {
        const int WindowWidth = 980;
        const int WindowHeight = 760;
        const int SideWidth = 330;
        const int FooterHeight = 64;
        const int CaptionHeight = 40;
        const int RowHeight = 28;
        const int LabelWidth = 92;

        sealed class Row {
            public string Name;
            public ServiceView View;
            public bool On;
            public int? After;
            public bool SavedOn;
            public int? SavedAfter;
        }

        sealed class Hit {
            public Rectangle Rect;
            public Action Click;
        }

        sealed class Field {
            public TextBox Box;
            public Rectangle Rect;
            public bool Used;
            public bool Mono;
            public bool Secret;
            public string Cue;
            public Func<string> Get;
        }

        sealed class Outcome {
            public string Text;
            public Tone Tone;
            public bool Busy;
        }

        sealed class Pane : Control {
            readonly NotifyForm _owner;

            internal Pane(NotifyForm owner) {
                _owner = owner;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                    ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                BackColor = Color.White;
                TabStop = false;
            }

            protected override void OnPaint(PaintEventArgs e) {
                _owner.PaintPane(e.Graphics);
            }

            protected override void OnMouseDown(MouseEventArgs e) {
                base.OnMouseDown(e);
                if (e.Button == MouseButtons.Left) _owner.Press(_owner._paneHits, e.Location);
            }

            protected override void OnMouseMove(MouseEventArgs e) {
                base.OnMouseMove(e);
                Cursor = Find(_owner._paneHits, e.Location) != null ? Cursors.Hand : Cursors.Default;
            }

            protected override void OnMouseWheel(MouseEventArgs e) {
                base.OnMouseWheel(e);
                _owner.ScrollBy(-e.Delta);
            }
        }

        readonly bool _snapshot;
        readonly int _fixedDpi;
        readonly Notifier _notifier;
        readonly NotifyConfig _draft;
        readonly string _notifyPath;
        readonly string _catalogPath;
        readonly List<Row> _rows = new List<Row>();
        readonly List<Field> _fields = new List<Field>();
        readonly List<Hit> _paneHits = new List<Hit>();
        readonly List<Hit> _formHits = new List<Hit>();
        readonly Outcome _dingResult = new Outcome();
        readonly Outcome _teamsResult = new Outcome();
        readonly Pane _pane;
        readonly Field _machine, _dingWebhook, _keyword, _secret, _mobiles, _teamsWebhook, _buttonText, _buttonUrl;
        List<Hit> _hits;
        Kit _kit;
        Board _board;
        int _scroll;
        int _contentHeight;
        bool _previewTeams;
        bool _previewRecover;
        bool _showSecret;
        bool _discard;
        string _footerError;
        string _savedConfig;

        internal event Action Saved;

        internal NotifyForm(NotifyConfig config, string notifyPath, string loadError, Board board, Notifier notifier,
            bool snapshot = false, int fixedDpi = 0) {
            _draft = config ?? new NotifyConfig();
            _board = board;
            _notifier = notifier;
            _snapshot = snapshot;
            _fixedDpi = fixedDpi;
            string catalog = board != null ? board.CatalogPath : null;
            _catalogPath = !string.IsNullOrEmpty(catalog)
                ? catalog
                : System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "services.json");
            _notifyPath = notifyPath ?? NotifyConfig.PathFor(catalog);
            if (!string.IsNullOrEmpty(loadError)) _footerError = "原来的通知设置读不出来，保存会覆盖它：" + loadError;
            if (board != null) {
                foreach (ServiceView service in board.Services) AddRow(service);
            }
            _kit = new Kit(Dpi);

            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            Text = "Tiny · 通知设置";
            BackColor = Color.White;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            if (!_snapshot) {
                _pane = new Pane(this);
                Controls.Add(_pane);
            }

            DingTalkSettings d = _draft.dingtalk;
            TeamsSettings t = _draft.teams;
            _machine = AddField(Environment.MachineName, false, false, () => _draft.machine, v => _draft.machine = v, null);
            _dingWebhook = AddField("https://oapi.dingtalk.com/robot/send?access_token=…", true, false, () => d.webhook, v => d.webhook = v, null);
            _keyword = AddField("和钉钉里填的一致", false, false, () => d.keyword, v => d.keyword = v, () => d.useKeyword = true);
            _secret = AddField("SEC 开头的密钥", true, true, () => d.secret, v => d.secret = v, () => d.useSign = true);
            _mobiles = AddField("手机号，逗号分开", false, false, () => d.mobiles, v => d.mobiles = v, () => d.at = "mobiles");
            _teamsWebhook = AddField("https://…/workflows/…", true, false, () => t.webhook, v => t.webhook = v, null);
            _buttonText = AddField("按钮文字", false, false, () => t.buttonText, v => t.buttonText = v, null);
            _buttonUrl = AddField("链接，可以不填，例如监控页面地址", false, false, () => t.buttonUrl, v => t.buttonUrl = v, null);
            _savedConfig = _draft.Format();
        }

        int Dpi {
            get {
                if (_fixedDpi > 0) return _fixedDpi;
                return IsHandleCreated && DeviceDpi > 0 ? DeviceDpi : 96;
            }
        }

        int S(float dip) {
            return _kit.S(dip);
        }

        bool Dirty {
            get { return _draft.Format() != _savedConfig || _rows.Any(row => row.On != row.SavedOn || row.After != row.SavedAfter); }
        }

        void AddRow(ServiceView service) {
            Row row = _rows.FirstOrDefault(r => r.Name == service.Name);
            if (row != null) {
                row.View = service;
                return;
            }
            _rows.Add(new Row {
                Name = service.Name,
                View = service,
                On = service.Notify,
                After = service.NotifyAfter,
                SavedOn = service.Notify,
                SavedAfter = service.NotifyAfter
            });
        }

        internal void UpdateBoard(Board board) {
            if (board == null || board.ScanFailed) return;
            _board = board;
            foreach (ServiceView service in board.Services) AddRow(service);
            Repaint();
        }

        internal void ShowResults(string dingtalk, Tone dingTone, string teams, Tone teamsTone) {
            _dingResult.Text = dingtalk;
            _dingResult.Tone = dingTone;
            _teamsResult.Text = teams;
            _teamsResult.Tone = teamsTone;
        }

        Field AddField(string cue, bool mono, bool secret, Func<string> get, Action<string> set, Action typed) {
            var field = new Field { Cue = cue, Mono = mono, Secret = secret, Get = get };
            _fields.Add(field);
            if (_snapshot) return field;
            var box = new TextBox {
                BorderStyle = BorderStyle.None,
                BackColor = Color.White,
                ForeColor = Kit.Plain,
                Text = get() ?? "",
                Visible = false,
                TabIndex = _fields.Count,
                UseSystemPasswordChar = secret,
                Font = mono ? _kit.Mono : _kit.Field
            };
            box.TextChanged += delegate {
                set(box.Text);
                if (typed != null && box.Text.Trim().Length > 0) typed();
                Repaint();
            };
            box.GotFocus += delegate {
                ScrollIntoView(field);
                _pane.Invalidate();
            };
            box.LostFocus += delegate { _pane.Invalidate(); };
            box.KeyPress += delegate(object sender, KeyPressEventArgs e) {
                if (e.KeyChar == '\r') e.Handled = true;
            };
            box.HandleCreated += delegate { SendMessage(box.Handle, 0x1501, (IntPtr)1, cue); };
            field.Box = box;
            _pane.Controls.Add(box);
            return field;
        }

        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            RebuildKit();
        }

        protected override void OnLoad(EventArgs e) {
            base.OnLoad(e);
            Rectangle area = Screen.FromControl(Owner ?? (Control)this).WorkingArea;
            ClientSize = new Size(Math.Min(S(WindowWidth), area.Width - S(40)), Math.Min(S(WindowHeight), area.Height - S(40)));
            MinimumSize = SizeFromClientSize(new Size(Math.Min(ClientSize.Width, S(780)), Math.Min(ClientSize.Height, S(420))));
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e) {
            base.OnDpiChanged(e);
            RebuildKit();
        }

        protected override void OnResize(EventArgs e) {
            base.OnResize(e);
            if (_pane != null)
                _pane.Bounds = new Rectangle(0, 0, Math.Max(1, ClientSize.Width - S(SideWidth)), Math.Max(1, ClientSize.Height - S(FooterHeight)));
            Invalidate();
        }

        void RebuildKit() {
            if (_snapshot || _kit.Dpi == Dpi) return;
            Kit old = _kit;
            _kit = new Kit(Dpi);
            foreach (Field field in _fields) {
                if (field.Box != null) field.Box.Font = field.Mono ? _kit.Mono : _kit.Field;
            }
            old.Dispose();
            OnResize(EventArgs.Empty);
            Repaint();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
            if (keyData == Keys.Escape) {
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e) {
            base.OnFormClosing(e);
            if (e.Cancel || _discard || e.CloseReason != CloseReason.UserClosing || !Dirty) return;
            DialogResult answer = MessageBox.Show(this, "通知设置改过了，要保存吗？", "Tiny", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (answer == DialogResult.Cancel || (answer == DialogResult.Yes && !Save())) e.Cancel = true;
        }

        protected override void Dispose(bool disposing) {
            if (disposing && _kit != null) {
                _kit.Dispose();
                _kit = null;
            }
            base.Dispose(disposing);
        }

        bool Save() {
            var errors = new List<string>();
            if (_draft.dingtalk.enabled) errors.AddRange(_draft.ChannelErrors(true));
            if (_draft.teams.enabled) errors.AddRange(_draft.ChannelErrors(false));
            if (errors.Count > 0) {
                _footerError = errors[0] + (errors.Count > 1 ? "（另有 " + (errors.Count - 1) + " 处）" : "");
                Repaint();
                return false;
            }
            try {
                _draft.Save(_notifyPath);
                if (_rows.Count > 0)
                    Catalog.SetNotify(_catalogPath, _rows.ToDictionary(row => row.Name, row => new NotifyChoice { On = row.On, After = row.After }));
            } catch (Exception ex) {
                _footerError = "保存失败：" + ex.Message;
                Repaint();
                return false;
            }
            _footerError = null;
            _savedConfig = _draft.Format();
            foreach (Row row in _rows) {
                row.SavedOn = row.On;
                row.SavedAfter = row.After;
            }
            Action saved = Saved;
            if (saved != null) saved();
            return true;
        }

        void SendTest(bool dingtalk) {
            Outcome outcome = dingtalk ? _dingResult : _teamsResult;
            if (outcome.Busy) return;
            List<string> errors = _draft.ChannelErrors(dingtalk);
            if (errors.Count > 0) {
                string error = errors[0];
                int colon = error.IndexOf('：');
                outcome.Text = "✗ " + (colon >= 0 ? error.Substring(colon + 1) : error);
                outcome.Tone = Tone.Bad;
                return;
            }
            NotifyConfig config = _draft.Clone();
            List<string> names = _rows.Where(row => row.On).Select(row => row.Name).ToList();
            outcome.Busy = true;
            outcome.Text = "发送中…";
            outcome.Tone = Tone.Plain;
            Task.Run(delegate {
                AlertMessage message = Alerts.Test(config, names, DateTime.Now);
                SendResult result = dingtalk ? Webhooks.SendDingTalk(config.dingtalk, message) : Webhooks.SendTeams(config.teams, message);
                try {
                    BeginInvoke(new Action(delegate {
                        outcome.Busy = false;
                        string at = DateTime.Now.ToString("HH:mm");
                        outcome.Text = result.Ok ? "✓ " + at + " 已送达" : "✗ " + at + " 失败：" + result.Error;
                        outcome.Tone = result.Ok ? Tone.Good : Tone.Bad;
                        Repaint();
                    }));
                } catch (InvalidOperationException) {
                }
            });
        }

        void Repaint() {
            if (_snapshot || IsDisposed) return;
            if (_pane != null) _pane.Invalidate();
            Invalidate();
        }

        void Press(List<Hit> hits, Point point) {
            Hit hit = Find(hits, point);
            if (hit == null) return;
            hit.Click();
            Repaint();
        }

        static Hit Find(List<Hit> hits, Point point) {
            for (int i = hits.Count - 1; i >= 0; i--) {
                if (hits[i].Rect.Contains(point)) return hits[i];
            }
            return null;
        }

        void AddHit(Graphics g, Rectangle rect, Action click) {
            if (g != null && _hits != null && click != null) _hits.Add(new Hit { Rect = rect, Click = click });
        }

        void ScrollBy(int delta) {
            if (_pane == null) return;
            int max = Math.Max(0, _contentHeight - _pane.Height);
            int next = Math.Max(0, Math.Min(max, _scroll + delta * S(60) / 120));
            if (next == _scroll) return;
            _scroll = next;
            _pane.Invalidate();
        }

        void ScrollIntoView(Field field) {
            if (_pane == null || !field.Used) return;
            int margin = S(12);
            if (field.Rect.Top < margin) ScrollBy((field.Rect.Top - margin) * 120 / S(60));
            else if (field.Rect.Bottom > _pane.Height - margin) ScrollBy((field.Rect.Bottom - _pane.Height + margin) * 120 / S(60));
        }

        void PickMinutes(Rectangle anchor, int? current, bool follow, Action<int?> pick) {
            if (_pane == null) return;
            var menu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true, Font = _kit.Body };
            if (follow) AddChoice(menu, "跟随默认（" + NotifyConfig.Minutes(_draft.AfterMinutes) + "）", current == null, () => pick(null));
            List<int> values = NotifyConfig.Choices.ToList();
            if (current.HasValue && !values.Contains(current.Value)) {
                values.Add(current.Value);
                values.Sort();
            }
            foreach (int value in values) {
                int minutes = value;
                AddChoice(menu, NotifyConfig.Minutes(minutes), current == minutes, () => pick(minutes));
            }
            menu.Closed += delegate { BeginInvoke(new Action(menu.Dispose)); };
            menu.Show(_pane, new Point(anchor.Left, anchor.Bottom + S(2)));
        }

        void AddChoice(ContextMenuStrip menu, string text, bool on, Action pick) {
            var item = new ToolStripMenuItem(text) { Checked = on };
            item.Click += delegate {
                pick();
                Repaint();
            };
            menu.Items.Add(item);
        }

        void PaintPane(Graphics g) {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.White);
            _paneHits.Clear();
            foreach (Field field in _fields) field.Used = false;
            _hits = _paneHits;
            _contentHeight = PaintForm(g, 0, -_scroll, _pane.Width);
            _hits = null;
            int view = _pane.Height;
            if (_contentHeight > view) {
                int track = view - S(8);
                int thumb = Math.Max(S(30), track * view / _contentHeight);
                int top = S(4) + (track - thumb) * _scroll / Math.Max(1, _contentHeight - view);
                Gfx.FillBox(g, new Rectangle(_pane.Width - S(8), top, S(5), thumb), S(2), Gfx.Hex(0xc4c4c4), Color.Empty);
            }
            if (_scroll > Math.Max(0, _contentHeight - view)) {
                _scroll = Math.Max(0, _contentHeight - view);
                _pane.Invalidate();
            }
            PlaceFields();
        }

        void PlaceFields() {
            foreach (Field field in _fields) {
                TextBox box = field.Box;
                if (box == null) continue;
                if (!field.Used) {
                    if (box.Visible) box.Visible = false;
                    continue;
                }
                int height = box.PreferredHeight;
                var bounds = new Rectangle(field.Rect.X + S(8), field.Rect.Y + (field.Rect.Height - height) / 2,
                    Math.Max(1, field.Rect.Width - S(16)), height);
                if (box.Bounds != bounds) box.Bounds = bounds;
                if (!box.Visible) box.Visible = true;
            }
        }

        protected override void OnPaint(PaintEventArgs e) {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            _formHits.Clear();
            _hits = _formHits;
            int side = S(SideWidth);
            int footer = S(FooterHeight);
            int body = ClientSize.Height - footer;
            PaintSide(g, new Rectangle(ClientSize.Width - side, 0, side, body));
            PaintFooter(g, new Rectangle(0, body, ClientSize.Width, footer));
            _hits = null;
        }

        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) Press(_formHits, e.Location);
        }

        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            Cursor = Find(_formHits, e.Location) != null ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseWheel(MouseEventArgs e) {
            base.OnMouseWheel(e);
            if (_pane != null && _pane.Bounds.Contains(e.Location)) ScrollBy(-e.Delta);
        }

        internal Bitmap RenderSnapshot() {
            int width = S(WindowWidth);
            int side = S(SideWidth);
            int caption = S(CaptionHeight);
            int footer = S(FooterHeight);
            int body = Math.Max(PaintForm(null, 0, 0, width - side), PaintSide(null, new Rectangle(width - side, 0, side, 0)));
            var bitmap = new Bitmap(width, caption + body + footer, PixelFormat.Format24bppRgb);
            using (Graphics g = Graphics.FromImage(bitmap)) {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.White);
                PaintCaption(g, width);
                PaintForm(g, 0, caption, width - side);
                PaintSide(g, new Rectangle(width - side, caption, side, body));
                PaintFooter(g, new Rectangle(0, caption + body, width, footer));
                using (var pen = new Pen(Gfx.Hex(0xc9c9c9))) g.DrawRectangle(pen, 0, 0, bitmap.Width - 1, bitmap.Height - 1);
            }
            return bitmap;
        }

        void PaintCaption(Graphics g, int width) {
            int height = S(CaptionHeight);
            using (var brush = new SolidBrush(Gfx.Hex(0xfafafa))) g.FillRectangle(brush, 0, 0, width, height);
            using (var pen = new Pen(Gfx.Hex(0xe5e5e5))) g.DrawLine(pen, 0, height - 1, width, height - 1);
            int logo = S(18);
            var spot = new Rectangle(S(14), (height - logo) / 2, logo, logo);
            using (var brush = new SolidBrush(Kit.Yellow)) g.FillEllipse(brush, spot);
            Kit.Centered(g, "T", _kit.Badge, Kit.Accent, spot);
            Kit.Mid(g, Text, _kit.Field, Kit.Plain, spot.Right + S(8), 0, height);
            int cx = width - S(23);
            int cy = height / 2;
            int arm = S(5);
            using (var pen = new Pen(Gfx.Hex(0x333333), Math.Max(1f, S(1.2f)))) {
                g.DrawLine(pen, cx - arm, cy - arm, cx + arm, cy + arm);
                g.DrawLine(pen, cx - arm, cy + arm, cx + arm, cy - arm);
            }
        }

        // Lays out and paints the left column; with a null Graphics it only measures. Returns the content height.
        int PaintForm(Graphics g, int left, int top, int width) {
            Kit k = _kit;
            int x = left + S(22);
            int right = left + width - S(22);
            int y = top + S(18);
            int rowH = S(RowHeight);
            int row = rowH + S(9);

            y += Heading(g, "推送规则", x, y) + S(10);
            int cx = x + Kit.Mid(g, "服务连续异常", k.Body, Kit.Plain, x, y, rowH) + S(8);
            Rectangle delay = Select(g, cx, y, NotifyConfig.Minutes(_draft.AfterMinutes), false, false,
                rect => PickMinutes(rect, _draft.AfterMinutes, false, value => _draft.after = value ?? NotifyConfig.DefaultAfter));
            cx = delay.Right + S(8);
            cx += Kit.Mid(g, "后推送", k.Body, Kit.Plain, cx, y, rowH) + S(18);
            Kit.Mid(g, "更新、重启时的短暂异常不会推送", k.Small, Kit.Sub, cx, y, rowH, right - cx);
            y += row;

            Rectangle recover = Check(g, x, y, rowH, _draft.recover, "恢复后再推送一条「恢复」", () => _draft.recover = !_draft.recover);
            cx = recover.Right + S(14);
            Kit.Mid(g, "连续正常 " + Alerts.RecoverMinutes + " 分钟才算恢复", k.Small, Kit.Sub, cx, y, rowH, right - cx);
            y += row;

            cx = x + Kit.Mid(g, "本机名称", k.Body, Kit.Plain, x, y, rowH) + S(8);
            FieldBox(g, _machine, new Rectangle(cx, y, S(180), rowH));
            cx += S(190);
            Kit.Mid(g, "写在每条消息里，区分是哪台机器", k.Small, Kit.Sub, cx, y, rowH, right - cx);
            y += row + S(12);

            int headH = Heading(g, "订阅的服务", x, y);
            if (_rows.Count > 0) {
                int lx = right - Link(null, "全不选", 0, 0, 0, null).Width;
                Link(g, "全不选", lx, y, headH, () => SetAll(false));
                lx -= Kit.Measure(" · ", k.Small).Width;
                Kit.Mid(g, " · ", k.Small, Kit.Link, lx, y, headH);
                lx -= Link(null, "全选", 0, 0, 0, null).Width;
                Link(g, "全选", lx, y, headH, () => SetAll(true));
            }
            y += headH + S(10);
            int itemH = S(40);
            var list = new Rectangle(x, y, right - x, Math.Max(1, _rows.Count) * itemH);
            if (g != null) Gfx.FillBox(g, list, S(6), Color.White, Kit.Frame);
            if (_rows.Count == 0)
                Kit.Mid(g, "清单里还没有服务，先在右键菜单「编辑服务清单」里加", k.Body, Kit.Sub, x + S(12), y, itemH, list.Width - S(24));
            for (int i = 0; i < _rows.Count; i++) {
                Row item = _rows[i];
                int ry = y + i * itemH;
                if (i > 0 && g != null)
                    using (var pen = new Pen(Kit.Divider)) g.DrawLine(pen, x + 1, ry, right - 2, ry);
                string label = item.After.HasValue
                    ? NotifyConfig.Minutes(item.After.Value)
                    : "跟随默认（" + NotifyConfig.Minutes(_draft.AfterMinutes) + "）";
                Rectangle select = Select(g, right - S(10), ry + (itemH - rowH) / 2, label, !item.On, true,
                    rect => PickMinutes(rect, item.After, true, value => item.After = value));
                var box = new Rectangle(x + S(10), ry + (itemH - S(16)) / 2, S(16), S(16));
                DrawCheck(g, box, item.On);
                Color color = StateColor(item.View);
                int dot = S(9);
                if (g != null)
                    using (var brush = new SolidBrush(color)) g.FillEllipse(brush, box.Right + S(10), ry + (itemH - dot) / 2, dot, dot);
                int nx = box.Right + S(10) + dot + S(9);
                int limit = select.X - S(12);
                nx += Kit.Mid(g, item.Name, k.Bold, Kit.Plain, nx, ry, itemH, limit - nx) + S(8);
                Kit.Mid(g, StateText(item.View), k.Small, color, nx, ry, itemH, limit - nx);
                AddHit(g, new Rectangle(x, ry, Math.Max(1, select.X - S(6) - x), itemH), () => item.On = !item.On);
            }
            y += list.Height + S(9) + S(12);

            y += Heading(g, "推送渠道", x, y) + S(10);
            y += DingTalkCard(g, x, y, right - x) + S(12);
            y += TeamsCard(g, x, y, right - x) + S(14);
            return y - top;
        }

        void SetAll(bool on) {
            foreach (Row row in _rows) row.On = on;
        }

        int DingTalkCard(Graphics g, int x, int y, int width) {
            if (g != null) Gfx.FillBox(g, new Rectangle(x, y, width, DingTalkCard(null, x, y, width)), S(8), Color.White, Kit.Frame);
            Kit k = _kit;
            DingTalkSettings d = _draft.dingtalk;
            int top = y;
            int ix = x + S(14);
            int right = x + width - S(14);
            int rowH = S(RowHeight);
            int row = rowH + S(9);
            y += S(12);
            y += CardHead(g, ix, y, right, Gfx.Hex(0x1677ff), "钉", "钉钉群机器人", "markdown 消息", d.enabled, () => d.enabled = !d.enabled);
            if (!d.enabled) return y + S(12) - top;
            y += S(11);
            int fx = ix + S(LabelWidth + 8);
            Kit.Mid(g, "Webhook 地址", k.Body, Kit.Plain, ix, y, rowH, S(LabelWidth));
            FieldBox(g, _dingWebhook, new Rectangle(fx, y, right - fx, rowH));
            y += row;

            int noteH = S(22);
            Kit.Mid(g, "安全设置", k.Body, Kit.Plain, ix, y, noteH, S(LabelWidth));
            Kit.Mid(g, "和钉钉里这个机器人勾选的保持一致，至少一项", k.Small, Kit.Sub, fx, y, noteH, right - fx);
            y += noteH + S(6);
            int vx = fx + S(22 + 6 + LabelWidth + 6);
            Check(g, fx, y, rowH, d.useKeyword, "自定义关键词", () => d.useKeyword = !d.useKeyword);
            FieldBox(g, _keyword, new Rectangle(vx, y, S(150), rowH));
            Kit.Mid(g, "每条消息末尾自动带上", k.Small, Kit.Sub, vx + S(160), y, rowH, right - vx - S(160));
            y += rowH + S(7);
            Check(g, fx, y, rowH, d.useSign, "加签", () => d.useSign = !d.useSign);
            int secretW = Math.Max(S(120), Math.Min(S(240), right - vx - S(50)));
            FieldBox(g, _secret, new Rectangle(vx, y, secretW, rowH));
            Link(g, _showSecret ? "隐藏" : "显示", vx + secretW + S(10), y, rowH, () => {
                _showSecret = !_showSecret;
                if (_secret.Box != null) _secret.Box.UseSystemPasswordChar = !_showSecret;
            });
            y += rowH + S(7);
            Check(g, fx, y, rowH, d.useIp, "IP 地址（段）", () => d.useIp = !d.useIp);
            Kit.Mid(g, "在钉钉里设置，这里不用填", k.Small, Kit.Sub, vx, y, rowH, right - vx);
            y += rowH + S(11);

            string mode = NotifyConfig.AtMode(d);
            Kit.Mid(g, "@ 提醒", k.Body, Kit.Plain, ix, y, rowH, S(LabelWidth));
            int ax = fx;
            ax = Radio(g, ax, y, rowH, mode == "none", "不提醒", () => d.at = "none").Right + S(14);
            ax = Radio(g, ax, y, rowH, mode == "all", "@所有人", () => d.at = "all").Right + S(14);
            ax = Radio(g, ax, y, rowH, mode == "mobiles", "@指定成员", () => d.at = "mobiles").Right + S(10);
            FieldBox(g, _mobiles, new Rectangle(ax, y, Math.Max(S(90), right - ax), rowH));
            y += row;
            y += Kit.Wrapped(g, "填成员在钉钉里绑定的手机号，用逗号分开；只在告警时 @，恢复不 @", k.Small, Kit.Sub, fx, y, right - fx) + S(12);
            y += TestRow(g, ix, y, right, _dingResult, () => SendTest(true));
            return y + S(14) - top;
        }

        int TeamsCard(Graphics g, int x, int y, int width) {
            if (g != null) Gfx.FillBox(g, new Rectangle(x, y, width, TeamsCard(null, x, y, width)), S(8), Color.White, Kit.Frame);
            Kit k = _kit;
            TeamsSettings t = _draft.teams;
            int top = y;
            int ix = x + S(14);
            int right = x + width - S(14);
            int rowH = S(RowHeight);
            int row = rowH + S(9);
            y += S(12);
            y += CardHead(g, ix, y, right, Gfx.Hex(0x5b5fc7), "T", "Microsoft Teams", "Adaptive Card 卡片", t.enabled, () => t.enabled = !t.enabled);
            if (!t.enabled) return y + S(12) - top;
            y += S(11);
            int fx = ix + S(LabelWidth + 8);
            Kit.Mid(g, "工作流地址", k.Body, Kit.Plain, ix, y, rowH, S(LabelWidth));
            FieldBox(g, _teamsWebhook, new Rectangle(fx, y, right - fx, rowH));
            y += rowH + S(6);
            y += Kit.Wrapped(g, "在频道的「工作流」里选「收到 webhook 请求时发布到频道」，复制生成的地址。旧的「传入 Webhook」连接器已停用",
                k.Small, Kit.Sub, fx, y, right - fx) + S(10);
            Kit.Mid(g, "卡片按钮", k.Body, Kit.Plain, ix, y, rowH, S(LabelWidth));
            FieldBox(g, _buttonText, new Rectangle(fx, y, S(110), rowH));
            FieldBox(g, _buttonUrl, new Rectangle(fx + S(118), y, right - fx - S(118), rowH));
            y += row + S(6);
            y += TestRow(g, ix, y, right, _teamsResult, () => SendTest(false));
            return y + S(14) - top;
        }

        int CardHead(Graphics g, int x, int y, int right, Color badgeColor, string badge, string name, string sub, bool on, Action toggle) {
            Kit k = _kit;
            int height = S(22);
            var mark = new Rectangle(x, y, height, height);
            if (g != null) {
                Gfx.FillBox(g, mark, S(6), badgeColor, Color.Empty);
                Kit.Centered(g, badge, k.Badge, Color.White, mark);
            }
            int switchW = S(36);
            int switchH = S(18);
            var track = new Rectangle(right - switchW, y + (height - switchH) / 2, switchW, switchH);
            string state = on ? "启用" : "未启用";
            int stateW = Kit.Measure(state, k.Small).Width;
            int nx = mark.Right + S(8);
            nx += Kit.Mid(g, name, k.Card, Kit.Plain, nx, y, height, track.X - stateW - S(20) - nx) + S(8);
            Kit.Mid(g, sub, k.Small, Kit.Sub, nx, y, height, track.X - stateW - S(20) - nx);
            Kit.Mid(g, state, k.Small, on ? Kit.Plain : Kit.Sub, track.X - S(8) - stateW, y, height);
            if (g != null) {
                Gfx.FillBox(g, track, switchH / 2, on ? Kit.Accent : Color.White, on ? Kit.Accent : Kit.Faint);
                int knob = S(12);
                int kx = on ? track.Right - S(3) - knob : track.X + S(3);
                using (var brush = new SolidBrush(on ? Color.White : Gfx.Hex(0x5f5f5f)))
                    g.FillEllipse(brush, kx, track.Y + (switchH - knob) / 2, knob, knob);
            }
            AddHit(g, new Rectangle(track.X - S(8) - stateW, y, track.Right - track.X + S(8) + stateW, height), toggle);
            return height;
        }

        int TestRow(Graphics g, int x, int y, int right, Outcome outcome, Action send) {
            Kit k = _kit;
            int rowH = S(RowHeight);
            Rectangle button = Button(g, x, y, "发送测试", false, !outcome.Busy, send, false);
            if (string.IsNullOrEmpty(outcome.Text)) return rowH;
            int tx = button.Right + S(12);
            Color color = outcome.Tone == Tone.Bad ? Kit.Bad : outcome.Tone == Tone.Good ? Kit.Good : Kit.Sub;
            int height = Kit.Wrapped(null, outcome.Text, k.Body, color, tx, y, right - tx);
            if (height <= Kit.LineHeight(k.Body) * 3 / 2) {
                Kit.Mid(g, outcome.Text, k.Body, color, tx, y, rowH, right - tx);
                return rowH;
            }
            Kit.Wrapped(g, outcome.Text, k.Body, color, tx, y + S(4), right - tx);
            return Math.Max(rowH, height + S(4));
        }

        int PaintSide(Graphics g, Rectangle r) {
            Kit k = _kit;
            if (g != null && r.Height > 0) {
                using (var brush = new SolidBrush(Kit.Soft)) g.FillRectangle(brush, r);
                using (var pen = new Pen(Gfx.Hex(0xececec))) g.DrawLine(pen, r.X, r.Y, r.X, r.Bottom);
            }
            int x = r.X + S(18);
            int right = r.Right - S(18);
            int y = r.Y + S(18);
            int tabsH = Kit.LineHeight(k.Small) + S(8);
            Kit.Mid(g, "消息预览", k.H2, Kit.Plain, x, y, tabsH);
            Tabs(g, right, y, new[] { "钉钉", "Teams" }, _previewTeams ? 1 : 0, i => _previewTeams = i == 1, true);
            y += tabsH + S(10);
            Tabs(g, x, y, new[] { "异常", "恢复" }, _previewRecover ? 1 : 0, i => _previewRecover = i == 1, false);
            y += tabsH + S(6);
            y += Kit.Wrapped(g, "按左边的设置和现在的服务状态生成", k.Small, Kit.Sub, x, y, right - x) + S(12);
            AlertMessage message = PreviewMessage();
            y += _previewTeams
                ? MessageArt.Teams(g, k, x, y, right - x, Webhooks.Teams(_draft.teams, message), null, true)
                : MessageArt.DingTalk(g, k, x, y, right - x, Webhooks.DingTalk(_draft.dingtalk, message), null, true);
            y += S(12);
            bool on = _previewTeams ? _draft.teams.enabled : _draft.dingtalk.enabled;
            if (!on) y += Kit.Wrapped(g, (_previewTeams ? "Teams" : "钉钉") + " 还没有启用，不会推送。", k.Small, Kit.Warn, x, y, right - x) + S(4);
            y += Kit.Wrapped(g, "同一轮里有几个服务到点，会合并成一条，不刷屏。\n一台机器开着几张便利贴，同一件事也只推一次。", k.Small, Kit.Sub, x, y, right - x);
            return y + S(18) - r.Y;
        }

        void PaintFooter(Graphics g, Rectangle r) {
            Kit k = _kit;
            using (var brush = new SolidBrush(Gfx.Hex(0xfafafa))) g.FillRectangle(brush, r);
            using (var pen = new Pen(Gfx.Hex(0xe8e8e8))) g.DrawLine(pen, r.X, r.Y, r.Right, r.Y);
            int x = r.X + S(22);
            int right = r.Right - S(22);
            int buttonH = S(RowHeight);
            int by = r.Y + (r.Height - buttonH) / 2;
            Rectangle save = Button(g, right, by, "保存", true, true, () => {
                if (Save()) Close();
            }, true);
            Rectangle cancel = Button(g, save.X - S(10), by, "取消", false, true, () => {
                _discard = true;
                Close();
            }, true);
            int width = cancel.X - S(20) - x;
            int line = Kit.LineHeight(k.Small);
            int ty = r.Y + (r.Height - line * 2 - S(3)) / 2;
            bool shared = Shared(_notifyPath) && Shared(_catalogPath);
            Kit.Text(g, "设置保存在 " + _notifyPath + "，订阅写进 " + _catalogPath + (shared ? "，本机登录的人共用" : ""), k.Small, Kit.Sub, x, ty, width);
            string status = _notifier == null || _notifier.Leader
                ? "本机的通知现在由这张便利贴负责发送"
                : "本机另一位用户的便利贴正在负责发送，保存后它也按这份设置推送";
            Kit.Text(g, _footerError ?? status, k.Small, _footerError != null ? Kit.Bad : Kit.Sub, x, ty + line + S(3), width);
        }

        static bool Shared(string path) {
            return path != null && path.StartsWith(@"C:\srv\", StringComparison.OrdinalIgnoreCase);
        }

        AlertMessage PreviewMessage() {
            Row row = _rows.FirstOrDefault(r => r.On && r.View != null && Alerts.Abnormal(r.View.State))
                ?? _rows.FirstOrDefault(r => r.On)
                ?? _rows.FirstOrDefault(r => r.View != null && Alerts.Abnormal(r.View.State))
                ?? _rows.FirstOrDefault();
            ServiceView view = row != null ? row.View : null;
            int after = row != null && row.After.HasValue ? row.After.Value : _draft.AfterMinutes;
            DateTime now = _board != null && _board.ScannedAt != default(DateTime) ? _board.ScannedAt : DateTime.Now;
            bool bad = view != null && Alerts.Abnormal(view.State);
            var item = new AlertItem {
                Name = row != null ? row.Name : "示例服务",
                State = bad ? view.State : RunState.Down
            };
            item.Since = bad && view.Since.HasValue ? view.Since.Value : now.AddMinutes(-after);
            if (bad) {
                item.Detail = Alerts.Item(view, new AlertTrack { Since = item.Since }, now, false).Detail;
            } else if (view != null && view.Ports.Count > 0) {
                PortView port = view.Ports[0];
                item.Detail = port.Port + (string.IsNullOrEmpty(port.Label) ? "" : " " + port.Label) + " 未监听";
            }
            DateTime at = item.Since.AddMinutes(after);
            if (_previewRecover) {
                item.Recovered = true;
                item.Detail = "";
                item.Until = at.AddMinutes(18);
                at = item.Until.AddMinutes(Alerts.RecoverMinutes);
            }
            return Alerts.Compose(new[] { item }, _draft.MachineName, at);
        }

        static string StateText(ServiceView view) {
            if (view == null || view.State == RunState.Unknown) return "未能检测";
            if (view.State == RunState.Up) return "正常";
            return Alerts.StateText(view.State) + (view.Since.HasValue ? " · " + view.Since.Value.ToString("HH:mm") + " 起" : "");
        }

        static Color StateColor(ServiceView view) {
            if (view == null) return Kit.Faint;
            switch (view.State) {
                case RunState.Up: return Kit.Good;
                case RunState.Partial: return Kit.Warn;
                case RunState.Down:
                case RunState.Unhealthy: return Kit.Bad;
                default: return Kit.Faint;
            }
        }

        int Heading(Graphics g, string text, int x, int y) {
            Kit.Text(g, text, _kit.H2, Kit.Plain, x, y);
            return Kit.LineHeight(_kit.H2);
        }

        Rectangle Link(Graphics g, string text, int x, int top, int height, Action click) {
            Size size = Kit.Measure(text, _kit.Small);
            var rect = new Rectangle(x, top, size.Width, Math.Max(height, size.Height));
            Kit.Mid(g, text, _kit.Small, Kit.Link, x, top, rect.Height);
            AddHit(g, rect, click);
            return rect;
        }

        Rectangle Select(Graphics g, int x, int top, string text, bool dim, bool fromRight, Action<Rectangle> click) {
            int width = Kit.Measure(text, _kit.Field).Width + S(36);
            var rect = new Rectangle(fromRight ? x - width : x, top, width, S(RowHeight));
            if (g != null) {
                Gfx.FillBox(g, rect, S(4), dim ? Gfx.Hex(0xf7f7f7) : Color.White, Kit.Border);
                if (!dim)
                    using (var pen = new Pen(Kit.Faint)) g.DrawLine(pen, rect.X + S(3), rect.Bottom - 1, rect.Right - S(4), rect.Bottom - 1);
                Kit.Mid(g, text, _kit.Field, dim ? Gfx.Hex(0x9a9a9a) : Kit.Plain, rect.X + S(9), rect.Y, rect.Height);
                float cx = rect.Right - S(14);
                float cy = rect.Y + rect.Height / 2f;
                float arm = S(3.5f);
                using (var pen = new Pen(dim ? Gfx.Hex(0xa0a0a0) : Gfx.Hex(0x555555), Math.Max(1f, S(1.4f)))) {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLines(pen, new[] { new PointF(cx - arm, cy - arm / 2), new PointF(cx, cy + arm / 2), new PointF(cx + arm, cy - arm / 2) });
                }
            }
            AddHit(g, rect, () => click(rect));
            return rect;
        }

        void FieldBox(Graphics g, Field field, Rectangle rect) {
            field.Rect = rect;
            field.Used = true;
            if (g == null) return;
            bool focus = field.Box != null && field.Box.Focused;
            Gfx.FillBox(g, rect, S(4), Color.White, Kit.Border);
            using (var pen = new Pen(focus ? Kit.Accent : Kit.Faint, focus ? S(2) : 1)) {
                int line = focus ? rect.Bottom - S(1) - 1 : rect.Bottom - 1;
                g.DrawLine(pen, rect.X + S(3), line, rect.Right - S(4), line);
            }
            if (_snapshot) {
                Font font = field.Mono ? _kit.Mono : _kit.Field;
                string value = field.Get() ?? "";
                int width = rect.Width - S(16);
                if (value.Length == 0) Kit.Mid(g, field.Cue, _kit.Field, Gfx.Hex(0x9a9a9a), rect.X + S(8), rect.Y, rect.Height, width);
                else Kit.Mid(g, field.Secret && !_showSecret ? new string('●', Math.Min(value.Length, 20)) : value, font, Kit.Plain, rect.X + S(8), rect.Y, rect.Height, width);
            }
            AddHit(g, rect, () => {
                if (field.Box != null) field.Box.Focus();
            });
        }

        Rectangle Check(Graphics g, int x, int top, int height, bool on, string label, Action click) {
            var box = new Rectangle(x, top + (height - S(16)) / 2, S(16), S(16));
            DrawCheck(g, box, on);
            int width = Kit.Mid(g, label, _kit.Body, Kit.Plain, box.Right + S(8), top, height);
            var rect = new Rectangle(x, top, box.Width + S(8) + width, height);
            AddHit(g, rect, click);
            return rect;
        }

        void DrawCheck(Graphics g, Rectangle box, bool on) {
            if (g == null) return;
            Gfx.FillBox(g, box, S(3), on ? Kit.Accent : Color.White, on ? Kit.Accent : Kit.Faint);
            if (!on) return;
            using (var pen = new Pen(Color.White, Math.Max(1.5f, S(2)))) {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new[] {
                    new PointF(box.X + box.Width * 0.26f, box.Y + box.Height * 0.52f),
                    new PointF(box.X + box.Width * 0.43f, box.Y + box.Height * 0.70f),
                    new PointF(box.X + box.Width * 0.76f, box.Y + box.Height * 0.32f)
                });
            }
        }

        Rectangle Radio(Graphics g, int x, int top, int height, bool on, string label, Action click) {
            int size = S(16);
            var circle = new Rectangle(x, top + (height - size) / 2, size, size);
            if (g != null) {
                using (var brush = new SolidBrush(Color.White)) g.FillEllipse(brush, circle.X, circle.Y, size - 1, size - 1);
                using (var pen = new Pen(on ? Kit.Accent : Kit.Faint)) g.DrawEllipse(pen, circle.X, circle.Y, size - 1, size - 1);
                if (on) {
                    int dot = S(8);
                    using (var brush = new SolidBrush(Kit.Accent))
                        g.FillEllipse(brush, circle.X + (size - 1 - dot) / 2f, circle.Y + (size - 1 - dot) / 2f, dot, dot);
                }
            }
            int width = Kit.Mid(g, label, _kit.Body, Kit.Plain, circle.Right + S(6), top, height);
            var rect = new Rectangle(x, top, size + S(6) + width, height);
            AddHit(g, rect, click);
            return rect;
        }

        Rectangle Button(Graphics g, int x, int top, string text, bool primary, bool enabled, Action click, bool fromRight) {
            Font font = primary ? _kit.FieldBold : _kit.Field;
            int width = Kit.Measure(text, font).Width + S(primary ? 44 : 28);
            var rect = new Rectangle(fromRight ? x - width : x, top, width, S(RowHeight));
            if (g != null) {
                Gfx.FillBox(g, rect, S(4), primary ? Kit.Yellow : Gfx.Hex(0xfdfdfd), primary ? Gfx.Hex(0xe0ad3a) : Gfx.Hex(0xc8c8c8));
                Kit.Centered(g, text, font, !enabled ? Kit.Faint : primary ? Kit.Ink : Kit.Plain, rect);
            }
            if (enabled) AddHit(g, rect, click);
            return rect;
        }

        Rectangle Tabs(Graphics g, int x, int top, string[] items, int selected, Action<int> pick, bool fromRight) {
            Font font = _kit.Small;
            int height = Kit.LineHeight(font) + S(8);
            int[] widths = items.Select(item => Kit.Measure(item, font).Width + S(24)).ToArray();
            int total = widths.Sum();
            if (fromRight) x -= total;
            var outer = new Rectangle(x, top, total, height);
            int radius = S(6);
            if (g != null) Gfx.FillBox(g, outer, radius, Color.White, Color.Empty);
            int cx = x;
            for (int i = 0; i < items.Length; i++) {
                var cell = new Rectangle(cx, top, widths[i], height);
                bool on = i == selected;
                if (g != null && on) {
                    bool first = i == 0;
                    bool last = i == items.Length - 1;
                    var shape = new Rectangle(cell.X, cell.Y, cell.Width - 1, cell.Height - 1);
                    using (GraphicsPath path = Gfx.Rounded(shape, first ? radius : 0, last ? radius : 0, last ? radius : 0, first ? radius : 0))
                    using (var brush = new SolidBrush(Kit.Accent))
                        g.FillPath(brush, path);
                }
                Kit.Centered(g, items[i], font, on ? Color.White : Kit.Plain, cell);
                int index = i;
                AddHit(g, cell, () => pick(index));
                cx += widths[i];
            }
            if (g != null) Gfx.FillBox(g, outer, radius, Color.Empty, Kit.Border);
            return outer;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
    }
}
