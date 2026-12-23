using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SuperClip
{
    internal class MsgWindow : NativeWindow
    {
        private readonly App _app;

        public MsgWindow(App app)
        {
            _app = app;
            CreateParams cp = new CreateParams();
            cp.Caption = "SuperClipboardMessageWindow";
            cp.X = 0;
            cp.Y = 0;
            cp.Width = 0;
            cp.Height = 0;
            cp.Style = 0;
            cp.ExStyle = 0;
            cp.Parent = IntPtr.Zero;
            try { CreateHandle(cp); } catch { }
            if (Handle == IntPtr.Zero)
            {
                // Fallback: wrap a built-in window class if the default NativeWindow class failed.
                cp.ClassName = "STATIC";
                try { CreateHandle(cp); } catch { }
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_CLIPBOARDUPDATE) { _app.OnClipboardUpdate(); return; }
            if (m.Msg == Native.WM_HOTKEY)
            {
                int id = (int)m.WParam;
                Log.Write("WM_HOTKEY id=0x" + id.ToString("x"));
                if (id == App.HOTKEY_ID || id == App.HOTKEY_ID_WINV) _app.TogglePanel();
                return;
            }
            if (m.Msg == Native.WM_APP_TOGGLE) { _app.TogglePanel(); return; }
            if (m.Msg == Native.WM_APP_ITEMS) { _app.OnItemsChanged(); return; }
            base.WndProc(ref m);
        }
    }

    internal class CaptureWorker
    {
        private readonly App _app;
        private readonly AutoResetEvent _ev = new AutoResetEvent(false);
        private readonly object _lock = new object();
        private Thread _th;
        private volatile bool _run = true;
        private string _source = "";

        public CaptureWorker(App app)
        {
            _app = app;
        }

        public void Start()
        {
            _th = new Thread(Loop);
            _th.IsBackground = true;
            _th.Name = "CaptureWorker";
            _th.SetApartmentState(ApartmentState.MTA);
            _th.Start();
        }

        public void Stop()
        {
            _run = false;
            _ev.Set();
        }

        public void Trigger(string source)
        {
            lock (_lock) { _source = source; }
            _ev.Set();
        }

        private void Loop()
        {
            while (_run)
            {
                _ev.WaitOne();
                if (!_run) break;
                string src;
                lock (_lock) { src = _source; }
                try { _app.CaptureOnce(src); }
                catch (Exception ex) { Log.Write("worker: " + ex); }
            }
        }
    }

    internal class App : ApplicationContext
    {
        public const int HOTKEY_ID = 0x1001;
        public const int HOTKEY_ID_WINV = 0x1002;
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunName = "SuperClipboard";
        private const string SysClipKey = @"Software\Microsoft\Clipboard";
        private const string AdvKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        private const string DisabledHotkeysName = "DisabledHotkeys";

        public Config Cfg;
        public Storage Store;
        public MsgWindow Msg;

        private NotifyIcon _tray;
        private PopupForm _popup;
        private CaptureWorker _worker;
        private string _lastSource = "未知来源";
        private volatile uint _selfSeq;
        private uint _lastSeq;
        private bool _hotkeyRegistered;
        private bool _winvRegistered;
        private ToolStripMenuItem _miStartup;
        private ToolStripMenuItem _miSysHist;
        private ToolStripMenuItem _miWinV;
        private ToolStripMenuItem _miAutoPaste;
        private uint _myPid;
        private bool _exiting;

        public IntPtr MsgHwnd { get { return Msg != null ? Msg.Handle : IntPtr.Zero; } }

        public App()
        {
            _myPid = (uint)Process.GetCurrentProcess().Id;
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SuperClipboard");
            Directory.CreateDirectory(root);
            Log.FilePath = Path.Combine(root, "app.log");
            Log.Write("启动 超级剪切板 v" + BuildInfo.Version);

            Cfg = Config.Load(root);
            // Re-assert the Run entry on every launch: the value may be missing (cleaned up,
            // moved exe) while startup=1 is still what the user asked for.
            EnsureStartupEntry(Cfg.Startup);
            Log.Write("exe=" + Application.ExecutablePath + " startup=" + (Cfg.Startup ? "1" : "0") + " runEntry=" + (IsStartupRegistered() ? "ok" : "missing"));
            Store = new Storage(root, Cfg);
            Store.Load();

            _popup = new PopupForm(this, Cfg, Store);

            Msg = new MsgWindow(this);
            Native.AddClipboardFormatListener(Msg.Handle);

            uint mods, vk;
            if (Config.TryParseHotkey(Cfg.Hotkey, out mods, out vk))
            {
                _hotkeyRegistered = Native.RegisterHotKey(Msg.Handle, HOTKEY_ID, mods | Native.MOD_NOREPEAT, vk);
                if (!_hotkeyRegistered) Log.Write("RegisterHotKey failed: " + Cfg.Hotkey + " err=" + Marshal.GetLastWin32Error());
            }
            else
            {
                Log.Write("bad hotkey in config: " + Cfg.Hotkey);
            }

            SetupTray();

            _worker = new CaptureWorker(this);
            _worker.Start();
            _worker.Trigger("启动时");

            if (Cfg.TakeOverWinV) SetupWinVTakeover(false);
            else if (Cfg.WinVOwned) RestoreWinVToExplorer(false);
        }

        // Removes V from DisabledHotkeys again so Explorer gets Win+V back.
        private void RestoreWinVToExplorer(bool notify)
        {
            bool changed = ReleaseVFromExplorer(false);
            if (changed) RestartExplorer();
            Cfg.WinVOwned = false;
            Cfg.TakeOverWinV = false;
            Cfg.Save();
            if (notify) ShowBalloon("超级剪切板", "已把 Win+V 还给 Windows（需要时按 " + Cfg.Hotkey + " 打开本工具）");
        }

        // ---------- Win+V takeover ----------
        // Explorer owns Win+V. We ask it to stop registering V via the DisabledHotkeys
        // registry value (one char per Win+<key> shortcut), restart Explorer if we just
        // changed that value, then register Win+V ourselves with RegisterHotKey.

        private string ReadDisabledHotkeys()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(AdvKey))
                {
                    if (k == null) return "";
                    object v = k.GetValue(DisabledHotkeysName);
                    return v == null ? "" : v.ToString();
                }
            }
            catch { return ""; }
        }

        private bool IsVReleasedFromExplorer()
        {
            string s = ReadDisabledHotkeys();
            return s.IndexOf('V') >= 0 || s.IndexOf('v') >= 0;
        }

        private bool ReleaseVFromExplorer(bool release)
        {
            string cur = ReadDisabledHotkeys();
            bool has = cur.IndexOf('V') >= 0 || cur.IndexOf('v') >= 0;
            if (release == has) return false;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(AdvKey))
                {
                    if (k == null) return false;
                    if (release)
                    {
                        // keep every other char the user had, append V once
                        string next = cur.Replace("v", "V").Replace("V", "") + "V";
                        k.SetValue(DisabledHotkeysName, next, RegistryValueKind.String);
                    }
                    else
                    {
                        string next = cur.Replace("v", "V").Replace("V", "");
                        if (next.Length == 0) k.DeleteValue(DisabledHotkeysName, false);
                        else k.SetValue(DisabledHotkeysName, next, RegistryValueKind.String);
                    }
                }
                return true;
            }
            catch (Exception ex) { Log.Write("ReleaseVFromExplorer: " + ex.Message); return false; }
        }

        private void RestartExplorer()
        {
            try
            {
                foreach (Process p in Process.GetProcessesByName("explorer"))
                {
                    try { p.Kill(); } catch { }
                }
                Thread.Sleep(500);
                try { Process.Start("explorer.exe"); } catch { }
                for (int i = 0; i < 40; i++)
                {
                    if (Native.FindWindow("Shell_TrayWnd", null) != IntPtr.Zero) break;
                    Thread.Sleep(150);
                }
                Thread.Sleep(300);
            }
            catch (Exception ex) { Log.Write("RestartExplorer: " + ex.Message); }
        }

        private bool TryRegisterWinV()
        {
            for (int i = 0; i < 20; i++)
            {
                if (Native.RegisterHotKey(Msg.Handle, HOTKEY_ID_WINV, Native.MOD_WIN | Native.MOD_NOREPEAT, 0x56))
                {
                    _winvRegistered = true;
                    return true;
                }
                Thread.Sleep(250);
            }
            return false;
        }

        private void SetupWinVTakeover(bool userAction)
        {
            bool changed = ReleaseVFromExplorer(true);
            if (changed && !Cfg.WinVOwned)
            {
                Cfg.WinVOwned = true;
                Cfg.Save();
            }
            if (changed)
            {
                RestartExplorer();
            }
            if (!changed && !_winvRegistered && IsVReleasedFromExplorer())
            {
                // Released earlier (registry) but Explorer may still hold Win+V until it restarts;
                // registering succeeds as soon as the key is free. Avoid a restart if it is already free.
            }
            bool ok = _winvRegistered || TryRegisterWinV();
            if (ok)
            {
                Log.Write("Win+V takeover active");
                if (userAction) ShowBalloon("超级剪切板", "已接管 Win+V：现在按 Win+V 打开超级剪切板");
            }
            else
            {
                Log.Write("Win+V takeover: RegisterHotKey failed, err=" + Marshal.GetLastWin32Error());
                if (userAction) ShowBalloon("超级剪切板", "Win+V 暂时无法注册（可能被其他程序占用）");
            }
        }

        private void ToggleTakeOverWinV()
        {
            bool currentlyReleased = IsVReleasedFromExplorer();
            if (!currentlyReleased)
            {
                Cfg.TakeOverWinV = true;
                Cfg.Save();
                SetupWinVTakeover(true);
            }
            else
            {
                if (_winvRegistered) { Native.UnregisterHotKey(Msg.Handle, HOTKEY_ID_WINV); _winvRegistered = false; }
                RestoreWinVToExplorer(true);
            }
        }

        // ---------- tray ----------

        private void SetupTray()
        {
            _tray = new NotifyIcon();
            _tray.Icon = MakeTrayIcon();
            _tray.Text = "超级剪切板";
            _tray.Visible = true;

            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem miShow = new ToolStripMenuItem("打开面板  (" + Cfg.Hotkey + ")");
            miShow.Click += delegate { TogglePanel(); };
            menu.Items.Add(miShow);
            menu.Items.Add(new ToolStripSeparator());
            _miStartup = new ToolStripMenuItem("开机自启");
            _miStartup.Click += delegate { SetStartup(!IsStartupRegistered()); };
            menu.Items.Add(_miStartup);
            _miWinV = new ToolStripMenuItem("用 Win+V 打开（接管系统 Win+V）");
            _miWinV.Click += delegate { ToggleTakeOverWinV(); };
            menu.Items.Add(_miWinV);
            _miAutoPaste = new ToolStripMenuItem("选中后自动粘贴");
            _miAutoPaste.Click += delegate
            {
                Cfg.AutoPaste = !Cfg.AutoPaste;
                Cfg.Save();
                ShowBalloon("超级剪切板", Cfg.AutoPaste ? "选中条目后将直接粘贴到原窗口" : "选中条目后只复制到剪贴板，请自行按 Ctrl+V");
            };
            menu.Items.Add(_miAutoPaste);
            _miSysHist = new ToolStripMenuItem("禁用系统剪贴板历史");
            _miSysHist.Click += delegate { SetSystemHistory(IsSystemHistoryEnabled()); };
            menu.Items.Add(_miSysHist);
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem miData = new ToolStripMenuItem("打开数据目录");
            miData.Click += delegate
            {
                try { Process.Start("explorer.exe", "\"" + Cfg.RootDir + "\""); }
                catch { }
            };
            menu.Items.Add(miData);
            ToolStripMenuItem miClear = new ToolStripMenuItem("清空未固定的记录");
            miClear.Click += delegate
            {
                int n = Store.ClearUnpinned();
                _popup.OnItemsChanged();
                ShowBalloon("超级剪切板", "已清空 " + n + " 条未固定记录");
            };
            menu.Items.Add(miClear);
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem miAbout = new ToolStripMenuItem("关于 超级剪切板  v" + BuildInfo.Version);
            miAbout.Click += delegate
            {
                MessageBox.Show(
                    "超级剪切板 v" + BuildInfo.Version + Environment.NewLine +
                    "轻量级剪贴板历史管理工具（单 exe，无需安装）" + Environment.NewLine +
                    "热键：" + Cfg.Hotkey + Environment.NewLine +
                    "数据目录：" + Cfg.RootDir,
                    "超级剪切板", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            menu.Items.Add(miAbout);
            ToolStripMenuItem miExit = new ToolStripMenuItem("退出");
            miExit.Click += delegate { ExitApp(); };
            menu.Items.Add(miExit);
            menu.Opening += delegate
            {
                _miStartup.Checked = IsStartupRegistered();
                _miWinV.Checked = IsVReleasedFromExplorer() && _winvRegistered;
                _miAutoPaste.Checked = Cfg.AutoPaste;
                _miSysHist.Checked = !IsSystemHistoryEnabled();
            };
            _tray.ContextMenuStrip = menu;
            _tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) TogglePanel();
            };
        }

        private Icon MakeTrayIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (GraphicsPath p = PopupForm.RoundPath(new RectangleF(1, 1, 30, 30), 7))
                using (SolidBrush b = new SolidBrush(Color.FromArgb(59, 130, 246)))
                    g.FillPath(b, p);
                using (SolidBrush w = new SolidBrush(Color.White))
                {
                    g.FillRectangle(w, 9, 9, 14, 16);
                    g.FillRectangle(w, 12, 6, 8, 5);
                }
                using (SolidBrush bl = new SolidBrush(Color.FromArgb(59, 130, 246)))
                {
                    g.FillRectangle(bl, 13, 7, 6, 3);
                    g.FillRectangle(bl, 12, 13, 8, 2);
                    g.FillRectangle(bl, 12, 17, 8, 2);
                    g.FillRectangle(bl, 12, 21, 5, 2);
                }
                IntPtr h = bmp.GetHicon();
                Icon tmp = Icon.FromHandle(h);
                Icon clone = (Icon)tmp.Clone();
                Native.DestroyIcon(h);
                return clone;
            }
        }

        private void ShowBalloon(string title, string text)
        {
            try { _tray.ShowBalloonTip(2500, title, text, ToolTipIcon.Info); }
            catch { }
        }

        // ---------- hotkey / hook ----------

        public void TogglePanel()
        {
            _popup.ShowPanel();
        }

        // ---------- clipboard ----------

        public bool IsOwnWindow(IntPtr h)
        {
            if (h == IntPtr.Zero) return false;
            try
            {
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                return pid == _myPid;
            }
            catch { return false; }
        }

        private string ForegroundProcessName()
        {
            try
            {
                IntPtr fg = Native.GetForegroundWindow();
                if (fg == IntPtr.Zero) return null;
                uint pid;
                Native.GetWindowThreadProcessId(fg, out pid);
                if (pid == 0 || pid == _myPid) return null;
                using (Process p = Process.GetProcessById((int)pid))
                {
                    return p.ProcessName;
                }
            }
            catch { return null; }
        }

        public void OnClipboardUpdate()
        {
            string src = ForegroundProcessName();
            if (!string.IsNullOrEmpty(src)) _lastSource = src;
            _worker.Trigger(_lastSource);
        }

        public void CaptureOnce(string source)
        {
            try
            {
                uint seq = Native.GetClipboardSequenceNumber();
                if (seq == _selfSeq || seq == _lastSeq) return;
                if (Native.GetClipboardOwner() == Msg.Handle) { _lastSeq = seq; return; }
                if (!ClipboardIo.OpenWithRetry(IntPtr.Zero, 30)) return;
                bool saved = false;
                try
                {
                    _lastSeq = seq;
                    if (ClipboardIo.IsPrivacyBlocked()) return;
                    if (Native.IsClipboardFormatAvailable(Native.CF_HDROP))
                    {
                        string[] files = ClipboardIo.ReadFiles();
                        if (files != null && files.Length > 0)
                        {
                            ClipItem it = Store.SaveFiles(files, source);
                            if (it != null) saved = true;
                        }
                    }
                    if (!saved && Native.IsClipboardFormatAvailable(Native.CF_UNICODETEXT))
                    {
                        string text = ClipboardIo.ReadUnicodeText();
                        if (text != null && text.Trim().Length > 0)
                        {
                            string html = null;
                            if (Native.IsClipboardFormatAvailable(ClipboardIo.FmtHtml)) html = ClipboardIo.ReadHtml();
                            ClipItem it = Store.SaveText(text, html, source);
                            if (it != null) saved = true;
                        }
                    }
                    if (!saved && (Native.IsClipboardFormatAvailable(ClipboardIo.FmtPng)
                        || Native.IsClipboardFormatAvailable(Native.CF_DIBV5)
                        || Native.IsClipboardFormatAvailable(Native.CF_DIB)
                        || Native.IsClipboardFormatAvailable(Native.CF_BITMAP)))
                    {
                        int w, h;
                        byte[] png = ClipboardIo.ReadImage(out w, out h);
                        if (png != null)
                        {
                            ClipItem it = Store.SaveImage(png, w, h, source);
                            if (it != null) saved = true;
                        }
                    }
                }
                finally
                {
                    Native.CloseClipboard();
                }
                if (saved) Native.PostMessage(Msg.Handle, Native.WM_APP_ITEMS, IntPtr.Zero, IntPtr.Zero);
            }
            catch (Exception ex)
            {
                Log.Write("CaptureOnce: " + ex);
            }
        }

        public void OnItemsChanged()
        {
            if (_popup != null) _popup.OnItemsChanged();
        }

        // Writes the item back to the clipboard, returns focus to the window/control the user
        // came from, and (when AutoPaste is on) pastes it right away with a single Ctrl+V.
        // keepPanel: Ctrl+Enter - copy only, keep the panel open for grabbing several items.
        public void SelectItem(ClipItem it, bool keepPanel, bool plainOnly)
        {
            if (it == null) return;
            _popup.BeginClose();
            bool ok = false;
            string err = null;
            try
            {
                ok = ClipboardIo.Write(it, plainOnly, Msg.Handle, Store, out err);
                if (ok) _selfSeq = Native.GetClipboardSequenceNumber();
                if (ok) DeliverAfterWrite(keepPanel);
            }
            catch (Exception ex)
            {
                Log.Write("SelectItem: " + ex);
                err = ex.Message;
            }
            finally
            {
                _popup.EndClose();
            }
            if (!ok) ShowBalloon("超级剪切板", err ?? "写入剪贴板失败");
        }

        // Ctrl+click multi selection: join the picked text items with newlines (in the order the
        // user picked them) and paste the combined text as one plain-text clipboard write.
        public void SelectMany(IList<ClipItem> items)
        {
            if (items == null || items.Count == 0) return;
            StringBuilder sb = new StringBuilder();
            int used = 0;
            for (int i = 0; i < items.Count; i++)
            {
                ClipItem it = items[i];
                if (it == null || it.Type != "text") continue;
                string t = Store.GetText(it);
                if (string.IsNullOrEmpty(t)) continue;
                t = t.TrimEnd('\r', '\n');
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(t);
                used++;
            }
            if (used == 0)
            {
                ShowBalloon("超级剪切板", "所选条目里没有可拼接的文本");
                return;
            }
            _popup.BeginClose();
            bool ok = false;
            string err = null;
            try
            {
                ok = ClipboardIo.WriteText(sb.ToString(), Msg.Handle, out err);
                if (ok) _selfSeq = Native.GetClipboardSequenceNumber();
                if (ok) DeliverAfterWrite(false);
            }
            catch (Exception ex)
            {
                Log.Write("SelectMany: " + ex);
                err = ex.Message;
            }
            finally
            {
                _popup.EndClose();
            }
            if (!ok) ShowBalloon("超级剪切板", err ?? "写入剪贴板失败");
        }

        // Shared tail: keep the panel open (flash a hint) or hide it, hand focus back to the
        // original window/control and, if AutoPaste is on, send one Ctrl+V.
        private void DeliverAfterWrite(bool keepPanel)
        {
            if (keepPanel && _popup.Visible)
            {
                _popup.FlashCopied();
                return;
            }
            IntPtr fg = _popup.PrevForeground;
            IntPtr focus = _popup.PrevFocus;
            _popup.HidePanel();
            if (fg != IntPtr.Zero && Native.IsWindow(fg))
            {
                Native.ForceForeground(fg, focus);
                if (Cfg.AutoPaste)
                {
                    Thread.Sleep(80);
                    Native.SendCtrlV();
                }
            }
        }

        // ---------- registry helpers ----------

        private static string StartupValue()
        {
            return "\"" + Application.ExecutablePath + "\"";
        }

        // True when the Run entry exists AND points at this exe (a stale path counts as missing).
        private bool IsStartupRegistered()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                {
                    if (k == null) return false;
                    object v = k.GetValue(RunName);
                    if (v == null) return false;
                    string s = v.ToString().Trim().Trim('"');
                    return string.Equals(s, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { return false; }
        }

        // Startup flag is the source of truth: make the registry match it on every launch,
        // so auto-start recovers by itself if the entry was cleaned or the exe moved.
        private void EnsureStartupEntry(bool on)
        {
            try
            {
                if (on)
                {
                    if (IsStartupRegistered()) return;
                    using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                    {
                        if (k == null) return;
                        k.SetValue(RunName, StartupValue());
                    }
                    Log.Write("startup entry rewritten: " + StartupValue());
                }
                else
                {
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                    {
                        if (k != null && k.GetValue(RunName) != null) k.DeleteValue(RunName, false);
                    }
                }
            }
            catch (Exception ex) { Log.Write("EnsureStartupEntry: " + ex); }
        }

        private void SetStartup(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (k == null) return;
                    if (on) k.SetValue(RunName, StartupValue());
                    else k.DeleteValue(RunName, false);
                }
                Cfg.Startup = on;
                Cfg.Save();
            }
            catch (Exception ex) { Log.Write("SetStartup: " + ex); }
        }

        private bool IsSystemHistoryEnabled()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(SysClipKey))
                {
                    if (k == null) return true;
                    object v = k.GetValue("EnableClipboardHistory");
                    if (v is int) return (int)v != 0;
                    return true;
                }
            }
            catch { return true; }
        }

        private void SetSystemHistory(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(SysClipKey))
                {
                    if (k == null) return;
                    k.SetValue("EnableClipboardHistory", on ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("EnableCloudClipboard", on ? 1 : 0, RegistryValueKind.DWord);
                }
            }
            catch (Exception ex) { Log.Write("SetSystemHistory: " + ex); }
        }

        // ---------- shutdown ----------

        public void ExitApp()
        {
            if (_exiting) return;
            _exiting = true;
            try
            {
                if (_hotkeyRegistered) Native.UnregisterHotKey(Msg.Handle, HOTKEY_ID);
                if (_winvRegistered) { Native.UnregisterHotKey(Msg.Handle, HOTKEY_ID_WINV); _winvRegistered = false; }
                // Give Win+V back to Explorer if we were the ones who released it.
                if (Cfg.WinVOwned)
                {
                    ReleaseVFromExplorer(false);
                    Cfg.WinVOwned = false;
                    Cfg.TakeOverWinV = false;
                    Cfg.Save();
                    RestartExplorer();
                }
                Native.RemoveClipboardFormatListener(Msg.Handle);
                if (_worker != null) _worker.Stop();
                if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
                if (_popup != null) { _popup.Hide(); _popup.Dispose(); }
                if (Msg != null) Msg.DestroyHandle();
            }
            catch (Exception ex) { Log.Write("ExitApp: " + ex); }
            ExitThread();
        }
    }
}
