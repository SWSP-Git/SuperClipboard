using System;
using System.Drawing;
using System.Windows.Forms;

namespace SuperClip.Sync
{
    internal sealed class SyncForm : Form
    {
        private readonly HttpServer _server;
        private readonly ItemStore _store;
        private readonly string _token;
        private readonly IntPtr _clipOwner;
        private readonly float _s;
        private Label _status;
        private TextBox _url;
        private Button _btnCopy;
        private Timer _timer;
        private int _startTicks;

        public SyncForm(HttpServer server, ItemStore store, string token, IntPtr clipOwner)
        {
            _server = server;
            _store = store;
            _token = token;
            _clipOwner = clipOwner;
            _s = 1f;
            try { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) { _s = g.DpiX / 96f; } }
            catch { }
            if (_s < 1f) _s = 1f;

            Text = "超级剪切板 · 跨设备同步 v" + BuildInfo.Version;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.FromArgb(24, 25, 28);
            ForeColor = Color.FromArgb(236, 238, 242);
            Font = new Font("Microsoft YaHei UI", 9f * _s);
            Icon = LoadIcon();
            int w = (int)(480 * _s);
            ClientSize = new Size(w, (int)(640 * _s));

            int pad = (int)(24 * _s);
            int y = (int)(16 * _s);

            Label title = new Label();
            title.Text = "手机扫码，临时互传文本";
            title.Font = new Font("Microsoft YaHei UI", 14f * _s, FontStyle.Bold);
            title.AutoSize = true;
            title.Location = new Point(pad, y);
            Controls.Add(title);
            y += (int)(36 * _s);

            Label sub = new Label();
            sub.Text = "局域网直连，不经过云端；文字只在内存里保留 " + TtlText(store.TtlMs);
            sub.ForeColor = Color.FromArgb(139, 147, 161);
            sub.AutoSize = true;
            sub.Location = new Point(pad, y);
            Controls.Add(sub);
            y += (int)(30 * _s);

            int qrSize = (int)(280 * _s);
            string url = server.Urls.Count > 0 ? server.Urls[0] : "";
            bool[,] m = QrCode.Encode(url, QrCode.EccMedium);
            int n = m.GetLength(0);
            int module = Math.Max(2, qrSize / (n + 8));
            PictureBox pic = new PictureBox();
            pic.Size = new Size(qrSize, qrSize);
            pic.Location = new Point((w - qrSize) / 2, y);
            pic.SizeMode = PictureBoxSizeMode.CenterImage;
            pic.BackColor = Color.White;
            pic.BorderStyle = BorderStyle.FixedSingle;
            pic.Image = QrCode.RenderMatrix(m, module, 4);
            Controls.Add(pic);
            y += qrSize + (int)(10 * _s);

            Label lblUrl = new Label();
            lblUrl.Text = "或手动在手机浏览器打开：";
            lblUrl.ForeColor = Color.FromArgb(139, 147, 161);
            lblUrl.AutoSize = true;
            lblUrl.Location = new Point(pad, y);
            Controls.Add(lblUrl);
            y += (int)(22 * _s);

            _url = new TextBox();
            _url.ReadOnly = true;
            _url.Text = url;
            _url.BackColor = Color.FromArgb(34, 36, 42);
            _url.ForeColor = Color.FromArgb(236, 238, 242);
            _url.BorderStyle = BorderStyle.FixedSingle;
            _url.Location = new Point(pad, y);
            _url.Width = w - pad * 2;
            _url.Height = (int)(24 * _s);
            _url.Font = new Font("Consolas", 8f * _s);
            _url.SelectionStart = 0;
            _url.SelectionLength = 0;
            Controls.Add(_url);
            y += (int)(32 * _s);

            _btnCopy = new Button();
            _btnCopy.Text = "复制链接";
            _btnCopy.FlatStyle = FlatStyle.Flat;
            _btnCopy.FlatAppearance.BorderColor = Color.FromArgb(70, 76, 86);
            _btnCopy.BackColor = Color.FromArgb(47, 51, 60);
            _btnCopy.ForeColor = Color.FromArgb(236, 238, 242);
            _btnCopy.Location = new Point(pad, y);
            _btnCopy.Size = new Size((int)(96 * _s), (int)(30 * _s));
            _btnCopy.Click += OnCopyUrl;
            Controls.Add(_btnCopy);
            y += (int)(38 * _s);

            _status = new Label();
            _status.Text = "已就绪：用手机扫描二维码即可打开页面";
            _status.AutoSize = false;
            _status.Location = new Point(pad, y);
            _status.Size = new Size(w - pad * 2, (int)(44 * _s));
            _status.ForeColor = Color.FromArgb(147, 197, 253);
            Controls.Add(_status);
            y += (int)(46 * _s);

            Label hint = new Label();
            hint.Text = "手机与电脑需在同一 Wi-Fi / 局域网。\r\n关闭本窗口即断开连接，内存中的内容全部清空，不会落盘。\r\n电脑收到的文本照常由超级剪切板本体记入历史。";
            hint.ForeColor = Color.FromArgb(107, 114, 128);
            hint.AutoSize = false;
            hint.Location = new Point(pad, y);
            hint.Size = new Size(w - pad * 2, (int)(100 * _s));
            Controls.Add(hint);

            _timer = new Timer();
            _timer.Interval = 1000;
            _timer.Tick += OnTick;
            _timer.Start();
        }

        private static Icon LoadIcon()
        {
            try
            {
                string exe = Application.ExecutablePath;
                Icon ico = Icon.ExtractAssociatedIcon(exe);
                if (ico != null) return ico;
            }
            catch { }
            return null;
        }

        private static string TtlText(int ttlMs)
        {
            if (ttlMs >= 60000 && ttlMs % 60000 == 0) return (ttlMs / 60000) + " 分钟";
            return Math.Max(1, ttlMs / 1000) + " 秒";
        }

        public void NotifyPhoneSend(string text)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke((Action)delegate()
                {
                    if (IsDisposed) return;
                    _status.Text = "手机发来 " + text.Length + " 个字符 → 已写入电脑剪贴板（" + DateTime.Now.ToString("HH:mm:ss") + "）";
                });
            }
            catch { }
        }

        public void NotifyPcCopy(string text)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke((Action)delegate()
                {
                    if (IsDisposed) return;
                    _status.Text = "已捕捉电脑剪贴板：" + text.Length + " 个字符 → 手机页面可见（" + DateTime.Now.ToString("HH:mm:ss") + "）";
                });
            }
            catch { }
        }

        private void OnCopyUrl(object sender, EventArgs e)
        {
            try
            {
                if (Native.SetClipboardText(_url.Text, _clipOwner))
                {
                    _btnCopy.Text = "已复制";
                    _status.Text = "配对链接已复制（发给手机即可打开）";
                }
                else _btnCopy.Text = "复制失败";
            }
            catch
            {
                _btnCopy.Text = "复制失败";
            }
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (_btnCopy.Text == "已复制" || _btnCopy.Text == "复制失败")
            {
                _startTicks++;
                if (_startTicks >= 2)
                {
                    _startTicks = 0;
                    _btnCopy.Text = "复制链接";
                }
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            try { if (_timer != null) _timer.Stop(); } catch { }
        }
    }
}
