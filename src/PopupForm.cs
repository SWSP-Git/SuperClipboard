using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace SuperClip
{
    internal class BufferedListBox : ListBox
    {
        // Raw client-pixel position of the last mouse message (taken straight from lParam, so it
        // is never affected by any coordinate scaling of MouseEventArgs).
        private Point _phys;
        public Point PhysicalMouse { get { return _phys; } }

        public BufferedListBox()
        {
            DoubleBuffered = true;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0200 || m.Msg == 0x0201 || m.Msg == 0x0202 || m.Msg == 0x0203)
            {
                long lp = m.LParam.ToInt64();
                _phys = new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF));
            }
            base.WndProc(ref m);
        }
    }

    internal class PopupForm : Form
    {
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const int CS_DROPSHADOW = 0x20000;
        private const int EM_SETCUEBANNER = 0x1501;

        private readonly App _app;
        private readonly Config _cfg;
        private readonly Storage _store;
        private float _s = 1f;

        private TextBox _search;
        private BufferedListBox _list;
        private Label _hint;
        private Label _count;

        private List<ClipItem> _view = new List<ClipItem>();
        private readonly List<string> _picked = new List<string>();
        private int _hotIndex = -1;
        private int _downIndex = -1;
        private IntPtr _prevFg = IntPtr.Zero;
        private IntPtr _prevFocus = IntPtr.Zero;
        private bool _closing;
        private bool _menuOpen;
        private bool _shownOnce;
        private Timer _flashTimer;
        private ContextMenuStrip _menu;
        private ClipItem _menuItem;
        private ToolStripMenuItem _miPickAll, _miPaste, _miCopyOnly, _miPlain, _miPin, _miDelete;
        private ToolStripSeparator _sepPick;

        private Font _fSearch, _fRow, _fMeta, _fFooter, _fBadge;
        private StringFormat _sfCenter;

        private static readonly Color Bg = Color.FromArgb(24, 25, 28);
        private static readonly Color FieldBg = Color.FromArgb(38, 40, 45);
        private static readonly Color RowHover = Color.FromArgb(34, 36, 41);
        private static readonly Color RowSel = Color.FromArgb(43, 55, 78);
        private static readonly Color PickBg = Color.FromArgb(30, 56, 48);
        private static readonly Color PickC = Color.FromArgb(74, 222, 128);
        private static readonly Color Fg = Color.FromArgb(236, 238, 242);
        private static readonly Color FgDim = Color.FromArgb(150, 156, 166);
        private static readonly Color Accent = Color.FromArgb(96, 165, 250);
        private static readonly Color AccentDim = Color.FromArgb(251, 191, 36);
        private static readonly Color BorderC = Color.FromArgb(56, 60, 68);

        public IntPtr PrevForeground { get { return _prevFg; } }
        public IntPtr PrevFocus { get { return _prevFocus; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOOLWINDOW;
                cp.ClassStyle |= CS_DROPSHADOW;
                return cp;
            }
        }

        public PopupForm(App app, Config cfg, Storage store)
        {
            _app = app;
            _cfg = cfg;
            _store = store;
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) { _s = g.DpiX / 96f; }
            }
            catch { _s = 1f; }
            if (_s < 1f) _s = 1f;

            InitFonts();

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            DoubleBuffered = true;
            BackColor = Bg;
            Text = "超级剪切板";
            ClientSize = new Size((int)(620 * _s), (int)(640 * _s));

            _search = new TextBox();
            _search.BorderStyle = BorderStyle.None;
            _search.BackColor = FieldBg;
            _search.ForeColor = Fg;
            _search.Font = _fSearch;
            _search.Multiline = false;
            _search.ShortcutsEnabled = true;
            _search.TextChanged += Search_TextChanged;
            _search.KeyDown += Search_KeyDown;
            _search.HandleCreated += delegate
            {
                Native.SendMessage(_search.Handle, EM_SETCUEBANNER, (IntPtr)1, "搜索剪切板内容…");
            };
            Controls.Add(_search);

            _list = new BufferedListBox();
            _list.DrawMode = DrawMode.OwnerDrawFixed;
            _list.ItemHeight = (int)(72 * _s);
            _list.BorderStyle = BorderStyle.None;
            _list.BackColor = Bg;
            _list.ForeColor = Fg;
            _list.IntegralHeight = false;
            _list.TabStop = false;
            _list.DrawItem += List_DrawItem;
            _list.MouseMove += List_MouseMove;
            _list.MouseLeave += List_MouseLeave;
            _list.MouseDown += List_MouseDown;
            _list.MouseUp += List_MouseUp;
            Controls.Add(_list);

            _hint = new Label();
            _hint.AutoSize = false;
            _hint.BackColor = Bg;
            _hint.ForeColor = FgDim;
            _hint.Font = _fFooter;
            _hint.TextAlign = ContentAlignment.MiddleLeft;
            _hint.AutoEllipsis = true;
            _hint.Text = "↑↓ 选择    Enter 粘贴    Ctrl+单击 多选    Ctrl+Enter 仅复制    Shift+Enter 纯文本    Del 删除    Esc 关闭";
            Controls.Add(_hint);

            _flashTimer = new Timer();
            _flashTimer.Interval = 1200;
            _flashTimer.Tick += delegate { _flashTimer.Stop(); UpdateCount(); };

            _count = new Label();
            _count.AutoSize = false;
            _count.BackColor = Bg;
            _count.ForeColor = FgDim;
            _count.Font = _fFooter;
            _count.TextAlign = ContentAlignment.MiddleRight;
            Controls.Add(_count);

            _sfCenter = new StringFormat();
            _sfCenter.Alignment = StringAlignment.Center;
            _sfCenter.LineAlignment = StringAlignment.Center;
            _sfCenter.FormatFlags = StringFormatFlags.NoWrap;

            _menu = new ContextMenuStrip();
            _miPickAll = new ToolStripMenuItem("合并粘贴所选条目", null, delegate { PastePicked(); });
            _sepPick = new ToolStripSeparator();
            _menu.Items.Add(_miPickAll);
            _menu.Items.Add(_sepPick);
            _miPaste = new ToolStripMenuItem("粘贴", null, delegate { DoMenuAction(0); });
            _miCopyOnly = new ToolStripMenuItem("仅复制（面板保持打开）", null, delegate { DoMenuAction(1); });
            _miPlain = new ToolStripMenuItem("纯文本粘贴", null, delegate { DoMenuAction(2); });
            _miPin = new ToolStripMenuItem("置顶 / 取消置顶", null, delegate { DoMenuAction(3); });
            _miDelete = new ToolStripMenuItem("删除", null, delegate { DoMenuAction(4); });
            _menu.Items.Add(_miPaste);
            _menu.Items.Add(_miCopyOnly);
            _menu.Items.Add(_miPlain);
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(_miPin);
            _menu.Items.Add(_miDelete);
            _menu.Opening += delegate
            {
                _menuOpen = true;
                UpdateMenuState();
            };
            _menu.Closed += Menu_Closed;
            _list.ContextMenuStrip = _menu;

            LayoutControls();
        }

        private static string PickFamily()
        {
            string[] names = new string[] { "Microsoft YaHei UI", "Microsoft YaHei", "Segoe UI" };
            for (int i = 0; i < names.Length; i++)
            {
                try
                {
                    using (FontFamily ff = new FontFamily(names[i])) { return names[i]; }
                }
                catch { }
            }
            return SystemFonts.MessageBoxFont.FontFamily.Name;
        }

        private void InitFonts()
        {
            string fam = PickFamily();
            _fSearch = new Font(fam, 15 * _s, FontStyle.Regular, GraphicsUnit.Pixel);
            _fRow = new Font(fam, 14.5f * _s, FontStyle.Regular, GraphicsUnit.Pixel);
            _fMeta = new Font(fam, 12 * _s, FontStyle.Regular, GraphicsUnit.Pixel);
            _fFooter = new Font(fam, 11.5f * _s, FontStyle.Regular, GraphicsUnit.Pixel);
            _fBadge = new Font(fam, 15 * _s, FontStyle.Bold, GraphicsUnit.Pixel);
        }

        // ---------- layout ----------

        private void LayoutControls()
        {
            if (_search == null || _list == null || _hint == null || _count == null) return;
            int pad = (int)(12 * _s);
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            int sbH = _search.PreferredHeight;
            int sbTop = pad + (int)(8 * _s);
            _search.SetBounds(pad + (int)(12 * _s), sbTop, w - pad * 2 - (int)(24 * _s), sbH);
            int listTop = pad + sbH + (int)(20 * _s);
            int footH = (int)(30 * _s);
            _list.SetBounds(pad, listTop, w - pad * 2, Math.Max(40, h - listTop - footH - (int)(4 * _s)));
            int hintW = (int)(w * 0.76);
            _hint.SetBounds(pad + (int)(6 * _s), h - footH - (int)(2 * _s), hintW, footH);
            _count.SetBounds(pad + hintW, h - footH - (int)(2 * _s), w - hintW - pad * 2 - (int)(6 * _s), footH);
        }

        private void ApplyRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            using (GraphicsPath p = RoundPath(new RectangleF(0, 0, Width, Height), 10 * _s))
            {
                Region old = Region;
                Region = new Region(p);
                if (old != null) old.Dispose();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutControls();
            ApplyRegion();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int pad = (int)(12 * _s);
            RectangleF sr = new RectangleF(pad, pad, ClientSize.Width - pad * 2, _search.Height + (int)(16 * _s));
            using (GraphicsPath path = RoundPath(sr, 9 * _s))
            using (SolidBrush b = new SolidBrush(FieldBg))
                g.FillPath(b, path);
            using (GraphicsPath bp = RoundPath(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 10 * _s))
            using (Pen p = new Pen(BorderC, 1f))
                g.DrawPath(p, bp);
        }

        public static GraphicsPath RoundPath(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = radius * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ---------- show / hide ----------

        public void ShowPanel()
        {
            if (Visible) { HidePanel(); return; }
            IntPtr fg = Native.GetForegroundWindow();
            if (fg != IntPtr.Zero && fg != Handle && !_app.IsOwnWindow(fg))
            {
                _prevFg = fg;
                _prevFocus = Native.GetFocusedWindowOf(fg);
            }
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            int w = Width, h = Height;
            if (h > wa.Height - 40) { h = wa.Height - 40; ClientSize = new Size(ClientSize.Width, h); }
            Location = new Point(wa.X + (wa.Width - w) / 2, wa.Y + (wa.Height - h) / 2 - (int)(wa.Height * 0.05));
            _search.Text = "";
            _picked.Clear();
            RefreshList();
            Show();
            _shownOnce = true;
            Native.ForceForeground(Handle);
            Activate();
            _search.Focus();
            _search.Select(0, 0);
            Log.Write("ShowPanel prevFg=" + _prevFg + " items=" + _view.Count);
        }

        public void HidePanel()
        {
            _hotIndex = -1;
            _picked.Clear();
            if (Visible) Hide();
        }

        public void BeginClose() { _closing = true; }
        public void EndClose() { _closing = false; }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (_closing) return;
            BeginInvoke(new MethodInvoker(CheckDeactivate));
        }

        private void CheckDeactivate()
        {
            if (_closing || !Visible) return;
            if (_menuOpen || _menu.Visible) return;
            IntPtr fg = Native.GetForegroundWindow();
            if (fg != IntPtr.Zero && _app.IsOwnWindow(fg)) return;
            HidePanel();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HidePanel();
                return;
            }
            base.OnFormClosing(e);
        }

        public void OnItemsChanged()
        {
            if (!Visible) return;
            ClipItem sel = SelectedItem();
            string selId = sel != null ? sel.Id : null;
            RefreshList();
            if (selId != null)
            {
                for (int i = 0; i < _view.Count; i++)
                {
                    if (_view[i].Id == selId)
                    {
                        _list.SelectedIndex = i;
                        EnsureVisible(i);
                        break;
                    }
                }
            }
        }

        // ---------- list ----------

        private void RefreshList()
        {
            string q = _search.Text == null ? "" : _search.Text.Trim();
            string[] terms = q.Length == 0 ? new string[0] : q.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            List<ClipItem> res = new List<ClipItem>();
            lock (_store.Sync)
            {
                for (int i = 0; i < _store.Items.Count; i++)
                {
                    ClipItem it = _store.Items[i];
                    if (Matches(it, terms)) res.Add(it);
                }
            }
            _view = res;
            for (int k = _picked.Count - 1; k >= 0; k--)
            {
                bool found = false;
                for (int i = 0; i < _view.Count; i++) { if (_view[i].Id == _picked[k]) { found = true; break; } }
                if (!found) _picked.RemoveAt(k);
            }
            _list.BeginUpdate();
            _list.Items.Clear();
            if (_view.Count > 0) _list.Items.AddRange(_view.ToArray());
            _list.EndUpdate();
            if (_view.Count > 0)
            {
                _list.SelectedIndex = 0;
                _list.TopIndex = 0;
            }
            else
            {
                _list.SelectedIndex = -1;
            }
            _hotIndex = -1;
            UpdateCount();
            _list.Invalidate();
        }

        private bool Matches(ClipItem it, string[] terms)
        {
            if (terms.Length == 0) return true;
            string hay = ((it.Preview ?? "") + "\n" + (it.Source ?? "")).ToLowerInvariant();
            bool all = true;
            for (int i = 0; i < terms.Length; i++)
            {
                if (hay.IndexOf(terms[i].ToLowerInvariant(), StringComparison.Ordinal) < 0) { all = false; break; }
            }
            if (all) return true;
            if (it.Type != "text" || it.Size > 1024 * 1024) return false;
            string text = _store.GetText(it);
            if (text == null) return false;
            string full = text.ToLowerInvariant();
            for (int i = 0; i < terms.Length; i++)
            {
                if (full.IndexOf(terms[i].ToLowerInvariant(), StringComparison.Ordinal) < 0) return false;
            }
            return true;
        }

        private void UpdateCount()
        {
            if (_picked.Count > 0) _count.Text = "已选 " + _picked.Count + " 条 · Enter 合并粘贴";
            else _count.Text = "显示 " + _view.Count + " / 共 " + _store.Count + " 条";
        }

        private void FlashCount(string msg)
        {
            _count.Text = msg;
            if (_flashTimer != null)
            {
                _flashTimer.Stop();
                _flashTimer.Start();
            }
        }

        public void FlashCopied()
        {
            FlashCount("已复制，按 Ctrl+V 粘贴");
        }

        // ---------- multi select (Ctrl+click) ----------

        private void TogglePick(ClipItem it)
        {
            if (it == null) return;
            if (it.Type != "text")
            {
                FlashCount("只有文本条目可以多选拼接");
                return;
            }
            if (_picked.Contains(it.Id)) _picked.Remove(it.Id);
            else _picked.Add(it.Id);
            UpdateCount();
            _list.Invalidate();
        }

        private List<ClipItem> PickedItems()
        {
            List<ClipItem> list = new List<ClipItem>();
            for (int k = 0; k < _picked.Count; k++)
            {
                for (int i = 0; i < _view.Count; i++)
                {
                    if (_view[i].Id == _picked[k]) { list.Add(_view[i]); break; }
                }
            }
            return list;
        }

        private void PastePicked()
        {
            List<ClipItem> items = PickedItems();
            if (items.Count == 0) return;
            _picked.Clear();
            _app.SelectMany(items);
        }

        private ClipItem SelectedItem()
        {
            int i = _list.SelectedIndex;
            if (i < 0 || i >= _view.Count) return null;
            return _view[i];
        }

        private void MoveSel(int delta)
        {
            if (_view.Count == 0) return;
            int i = _list.SelectedIndex + delta;
            if (i < 0) i = 0;
            if (i >= _view.Count) i = _view.Count - 1;
            _list.SelectedIndex = i;
            EnsureVisible(i);
        }

        private void EnsureVisible(int i)
        {
            int ih = Math.Max(1, _list.ItemHeight);
            int visible = Math.Max(1, _list.ClientSize.Height / ih);
            if (i < _list.TopIndex) _list.TopIndex = i;
            else if (i >= _list.TopIndex + visible) _list.TopIndex = i - visible + 1;
        }

        private void EnsureVisibleKeepSelection(ClipItem keep)
        {
            if (keep == null) return;
            for (int i = 0; i < _view.Count; i++)
            {
                if (_view[i].Id == keep.Id)
                {
                    _list.SelectedIndex = i;
                    EnsureVisible(i);
                    return;
                }
            }
        }

        // ---------- input ----------

        private void Search_TextChanged(object sender, EventArgs e)
        {
            if (!_shownOnce) return;
            RefreshList();
        }

        private void Search_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Down) { MoveSel(1); e.Handled = true; e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Up) { MoveSel(-1); e.Handled = true; e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.PageDown) { MoveSel(8); e.Handled = true; e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.PageUp) { MoveSel(-8); e.Handled = true; e.SuppressKeyPress = true; }
            else if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                if (_picked.Count > 0) { PastePicked(); return; }
                ClipItem it = SelectedItem();
                if (it != null) _app.SelectItem(it, e.Control, e.Shift && !e.Control);
            }
            else if (e.Control && e.KeyCode == Keys.Space)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                TogglePick(SelectedItem());
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                HidePanel();
            }
            else if (e.KeyCode == Keys.Delete)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                DeleteSelected();
            }
        }

        private void DeleteSelected()
        {
            ClipItem it = SelectedItem();
            if (it == null) return;
            int idx = _list.SelectedIndex;
            _picked.Remove(it.Id);
            _store.Delete(it);
            RefreshList();
            if (_view.Count > 0)
            {
                int i = Math.Min(idx, _view.Count - 1);
                _list.SelectedIndex = i;
                EnsureVisible(i);
            }
        }

        private void List_MouseMove(object sender, MouseEventArgs e)
        {
            int idx = _list.IndexFromPoint(_list.PhysicalMouse);
            if (idx != _hotIndex)
            {
                _hotIndex = idx;
                _list.Invalidate();
            }
        }

        private void List_MouseLeave(object sender, EventArgs e)
        {
            if (_hotIndex != -1) { _hotIndex = -1; _list.Invalidate(); }
        }

        private void List_MouseDown(object sender, MouseEventArgs e)
        {
            int idx = _list.IndexFromPoint(_list.PhysicalMouse);
            if (e.Button == MouseButtons.Right)
            {
                if (idx >= 0 && idx < _view.Count)
                {
                    _list.SelectedIndex = idx;
                    _menuItem = _view[idx];
                }
                else
                {
                    _menuItem = null;
                }
            }
            else if (e.Button == MouseButtons.Left)
            {
                _downIndex = idx;
            }
        }

        private void List_MouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            Point mp = _list.PhysicalMouse;
            int idx = _list.IndexFromPoint(mp);
            if (idx >= 0 && idx < _view.Count && idx == _downIndex)
            {
                ClipItem it = _view[idx];
                _downIndex = -1;
                if ((ModifierKeys & Keys.Control) == Keys.Control)
                {
                    // Ctrl+click: toggle this item in the multi-select set and keep the panel open.
                    _list.SelectedIndex = idx;
                    TogglePick(it);
                    _search.Focus();
                    return;
                }
                if (_picked.Count > 0)
                {
                    // There was a pending multi-selection; a plain click drops it and pastes this row.
                    _picked.Clear();
                }
                _app.SelectItem(it, false, false);
                return;
            }
            _downIndex = -1;
            _search.Focus();
        }

        private void Menu_Closed(object sender, ToolStripDropDownClosedEventArgs e)
        {
            _menuOpen = false;
            if (!IsDisposed) BeginInvoke(new MethodInvoker(delegate
            {
                if (Visible && !_closing)
                {
                    Native.ForceForeground(Handle);
                    _search.Focus();
                }
            }));
        }

        private void UpdateMenuState()
        {
            _miPickAll.Text = "合并粘贴所选 " + _picked.Count + " 条";
            _miPickAll.Visible = _picked.Count > 0;
            _sepPick.Visible = _picked.Count > 0;
            if (_menuItem == null) return;
            _miPlain.Enabled = _menuItem.Type == "text" && _menuItem.HasHtml;
            _miPin.Text = _menuItem.Pinned ? "取消置顶" : "置顶";
        }

        private void DoMenuAction(int action)
        {
            ClipItem it = _menuItem;
            if (it == null) return;
            if (action == 0) { _app.SelectItem(it, false, false); }
            else if (action == 1) { _app.SelectItem(it, true, false); }
            else if (action == 2) { _app.SelectItem(it, false, true); }
            else if (action == 3)
            {
                _store.TogglePin(it);
                RefreshList();
                EnsureVisibleKeepSelection(it);
            }
            else if (action == 4)
            {
                _store.Delete(it);
                RefreshList();
            }
        }

        // ---------- drawing ----------

        private void List_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _view.Count) return;
            ClipItem it = _view[e.Index];
            Graphics g = e.Graphics;
            Rectangle b = e.Bounds;
            bool sel = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            bool picked = _picked.Contains(it.Id);
            Color back = picked ? PickBg : (sel ? RowSel : (e.Index == _hotIndex ? RowHover : Bg));
            using (SolidBrush sb = new SolidBrush(back)) g.FillRectangle(sb, b);
            if (picked || sel)
            {
                using (SolidBrush sb = new SolidBrush(picked ? PickC : Accent))
                    g.FillRectangle(sb, new Rectangle(b.X, b.Y + (int)(6 * _s), Math.Max(2, (int)(3 * _s)), b.Height - (int)(12 * _s)));
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            int padX = (int)(14 * _s);
            int badge = (int)(42 * _s);
            Rectangle br = new Rectangle(b.X + padX, b.Y + (b.Height - badge) / 2, badge, badge);
            DrawBadge(g, it, br);

            int tx = br.Right + (int)(12 * _s);
            int rightPad = (int)(14 * _s);
            int starW = (int)(24 * _s);
            int tw = b.Right - tx - rightPad - starW;
            if (tw < 40) tw = 40;
            int line1H = (int)(_fRow.GetHeight(g) + 2);
            int line2H = (int)(_fMeta.GetHeight(g) + 2);
            int ty = b.Y + (b.Height - line1H - line2H) / 2;

            string line1 = string.IsNullOrEmpty(it.Preview) ? it.Type : it.Preview;
            string line2 = MetaLine(it);
            TextFormatFlags flags = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Left;
            Rectangle r1 = new Rectangle(tx, ty, tw, line1H);
            Rectangle r2 = new Rectangle(tx, ty + line1H, tw, line2H);
            TextRenderer.DrawText(g, line1, _fRow, r1, sel ? Color.White : Fg, flags);
            TextRenderer.DrawText(g, line2, _fMeta, r2, FgDim, flags);
            if (it.Pinned)
            {
                Rectangle pr = new Rectangle(b.Right - rightPad - starW, ty, starW, line1H);
                TextRenderer.DrawText(g, "★", _fMeta, pr, AccentDim, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
            if (picked)
            {
                int px = b.Right - rightPad - starW - (it.Pinned ? starW : 0);
                Rectangle cr = new Rectangle(px, ty, starW, line1H);
                TextRenderer.DrawText(g, "✓", _fBadge, cr, PickC, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }

        private void DrawBadge(Graphics g, ClipItem it, Rectangle r)
        {
            if (it.Type == "image")
            {
                Bitmap th = GetThumb(it);
                using (GraphicsPath path = RoundPath(r, 7 * _s))
                using (SolidBrush pb = new SolidBrush(FieldBg))
                    g.FillPath(pb, path);
                if (th != null)
                {
                    Rectangle dst = FitRect(r, th.Width, th.Height);
                    Region old = g.Clip;
                    using (GraphicsPath path = RoundPath(r, 7 * _s))
                        g.SetClip(path, CombineMode.Intersect);
                    g.DrawImage(th, dst);
                    g.Clip = old;
                }
                return;
            }
            using (GraphicsPath path = RoundPath(r, 9 * _s))
            using (SolidBrush b = new SolidBrush(FieldBg))
                g.FillPath(b, path);
            string glyph = it.Type == "files" ? "F" : "T";
            Color col = it.Type == "files" ? AccentDim : Accent;
            using (SolidBrush b = new SolidBrush(col))
                g.DrawString(glyph, _fBadge, b, new RectangleF(r.X, r.Y + (float)_s, r.Width, r.Height), _sfCenter);
        }

        private static Rectangle FitRect(Rectangle box, int w, int h)
        {
            if (w <= 0 || h <= 0) return box;
            double k = Math.Min((double)box.Width / w, (double)box.Height / h);
            int dw = Math.Max(1, (int)Math.Round(w * k));
            int dh = Math.Max(1, (int)Math.Round(h * k));
            return new Rectangle(box.X + (box.Width - dw) / 2, box.Y + (box.Height - dh) / 2, dw, dh);
        }

        private Bitmap GetThumb(ClipItem it)
        {
            if (it.Thumb != null) return it.Thumb;
            try
            {
                string p = Path.Combine(it.Dir, "thumb.png");
                if (!File.Exists(p)) p = Path.Combine(it.Dir, "content.png");
                if (File.Exists(p))
                {
                    using (FileStream fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (Image img = Image.FromStream(fs))
                    {
                        it.Thumb = new Bitmap(img);
                    }
                }
            }
            catch { it.Thumb = null; }
            return it.Thumb;
        }

        private string MetaLine(ClipItem it)
        {
            string src = string.IsNullOrEmpty(it.Source) ? "未知来源" : it.Source;
            string s = src + "  ·  " + it.TimeText();
            if (it.Type == "text")
            {
                s += "  ·  " + FormatSize(it.Size);
                if (it.Chars > 0) s += "  ·  " + it.Chars + " 字";
            }
            else if (it.Type == "image") s += "  ·  " + FormatSize(it.Size);
            else if (it.Type == "files") s += "  ·  " + it.FileCount + " 个文件";
            return s;
        }

        private static string FormatSize(long n)
        {
            if (n < 1024) return n + " B";
            if (n < 1024 * 1024) return (n / 1024.0).ToString("0.0") + " KB";
            if (n < 1024L * 1024 * 1024) return (n / 1024.0 / 1024.0).ToString("0.0") + " MB";
            return (n / 1024.0 / 1024.0 / 1024.0).ToString("0.00") + " GB";
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_fSearch != null) _fSearch.Dispose();
                if (_fRow != null) _fRow.Dispose();
                if (_fMeta != null) _fMeta.Dispose();
                if (_fFooter != null) _fFooter.Dispose();
                if (_fBadge != null) _fBadge.Dispose();
                if (_sfCenter != null) _sfCenter.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
