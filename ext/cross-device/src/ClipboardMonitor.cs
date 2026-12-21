using System;
using System.Windows.Forms;

namespace SuperClip.Sync
{
    // Hidden top-level window that listens for WM_CLIPBOARDUPDATE.
    // Skips updates that were caused by our own writes (clipboard owner == this window).
    // Notifications are debounced through a short timer: the clipboard may still be held
    // open by the app that just wrote it, in which case the read is retried a few times.
    internal sealed class ClipboardMonitor : NativeWindow, IDisposable
    {
        private const int WM_CLIPBOARDUPDATE = 0x031D;
        private const int RetryLimit = 8;

        public event Action<string> TextCopied;

        private readonly Timer _timer;
        private bool _registered;
        private uint _lastSeq;
        private int _attempts;

        public ClipboardMonitor()
        {
            CreateParams cp = new CreateParams();
            cp.Caption = "SuperClipboardSyncWindow";
            cp.X = 0; cp.Y = 0; cp.Width = 0; cp.Height = 0;
            cp.Style = 0;
            CreateHandle(cp);
            _registered = Native.AddClipboardFormatListener(Handle);

            _timer = new Timer();
            _timer.Interval = 70;
            _timer.Tick += delegate
            {
                _timer.Stop();
                ReadClipboard();
            };
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_CLIPBOARDUPDATE)
            {
                try
                {
                    if (!_timer.Enabled)
                    {
                        _attempts = 0;
                        _timer.Start();
                    }
                }
                catch { }
                return;
            }
            base.WndProc(ref m);
        }

        private void ReadClipboard()
        {
            try
            {
                uint seq = Native.GetClipboardSequenceNumber();
                if (seq == _lastSeq) return;
                if (Native.GetClipboardOwner() == Handle)
                {
                    _lastSeq = seq;
                    return;
                }
                string text = Native.GetClipboardText();
                if (text == null)
                {
                    // Clipboard still locked, or it holds no text: retry a few times, then give up.
                    _attempts++;
                    if (_attempts < RetryLimit)
                    {
                        _timer.Start();
                        return;
                    }
                    _lastSeq = seq;
                    return;
                }
                _lastSeq = seq;
                if (text.Length > 0)
                {
                    Action<string> h = TextCopied;
                    if (h != null) h(text);
                }
            }
            catch { }
        }

        public void Dispose()
        {
            if (_registered)
            {
                _registered = false;
                try { Native.RemoveClipboardFormatListener(Handle); } catch { }
            }
            try { if (_timer != null) _timer.Stop(); } catch { }
            if (Handle != IntPtr.Zero) DestroyHandle();
        }
    }
}
