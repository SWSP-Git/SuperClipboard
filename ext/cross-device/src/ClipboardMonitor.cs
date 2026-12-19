using System;
using System.Windows.Forms;

namespace SuperClip.Sync
{
    // Hidden top-level window that listens for WM_CLIPBOARDUPDATE.
    // Skips updates that were caused by our own writes (clipboard owner == this window).
    internal sealed class ClipboardMonitor : NativeWindow, IDisposable
    {
        private const int WM_CLIPBOARDUPDATE = 0x031D;

        public event Action<string> TextCopied;

        private bool _registered;
        private uint _lastSeq;

        public ClipboardMonitor()
        {
            CreateParams cp = new CreateParams();
            cp.Caption = "SuperClipboardSyncWindow";
            cp.X = 0; cp.Y = 0; cp.Width = 0; cp.Height = 0;
            cp.Style = 0;
            CreateHandle(cp);
            _registered = Native.AddClipboardFormatListener(Handle);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_CLIPBOARDUPDATE)
            {
                try
                {
                    uint seq = Native.GetClipboardSequenceNumber();
                    if (seq != _lastSeq)
                    {
                        _lastSeq = seq;
                        if (Native.GetClipboardOwner() != Handle)
                        {
                            string text = Native.GetClipboardText();
                            if (!string.IsNullOrEmpty(text))
                            {
                                Action<string> h = TextCopied;
                                if (h != null) h(text);
                            }
                        }
                    }
                }
                catch { }
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (_registered)
            {
                _registered = false;
                try { Native.RemoveClipboardFormatListener(Handle); } catch { }
            }
            if (Handle != IntPtr.Zero) DestroyHandle();
        }
    }
}
