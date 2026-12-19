using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace SuperClip.Sync
{
    internal static class Native
    {
        public const uint CF_UNICODETEXT = 13;
        private const uint GMEM_MOVEABLE = 0x0002;

        [DllImport("user32.dll", SetLastError = true)] public static extern bool OpenClipboard(IntPtr hWndNewOwner);
        [DllImport("user32.dll")] public static extern bool CloseClipboard();
        [DllImport("user32.dll")] public static extern bool EmptyClipboard();
        [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);
        [DllImport("user32.dll")] public static extern IntPtr GetClipboardData(uint uFormat);
        [DllImport("user32.dll")] public static extern bool IsClipboardFormatAvailable(uint format);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr GlobalLock(IntPtr hMem);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool GlobalUnlock(IntPtr hMem);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern UIntPtr GlobalSize(IntPtr hMem);
        [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")] public static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll", SetLastError = true)] public static extern bool AddClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        public static void SetDpiAware()
        {
            try
            {
                if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return;
            }
            catch { }
            try { SetProcessDPIAware(); } catch { }
        }

        // Reads CF_UNICODETEXT. Caller must already have the clipboard open.
        public static string ReadUnicodeTextOpened()
        {
            if (!IsClipboardFormatAvailable(CF_UNICODETEXT)) return null;
            IntPtr h = GetClipboardData(CF_UNICODETEXT);
            if (h == IntPtr.Zero) return null;
            ulong size = GlobalSize(h).ToUInt64();
            int maxChars = (int)(size / 2);
            if (maxChars <= 0) return null;
            IntPtr p = GlobalLock(h);
            if (p == IntPtr.Zero) return null;
            try
            {
                int len = 0;
                while (len < maxChars && Marshal.ReadInt16(p, len * 2) != 0) len++;
                return Marshal.PtrToStringUni(p, len);
            }
            finally { GlobalUnlock(h); }
        }

        public static string GetClipboardText()
        {
            if (!OpenClipboard(IntPtr.Zero)) return null;
            try { return ReadUnicodeTextOpened(); }
            finally { CloseClipboard(); }
        }

        public static bool SetClipboardText(string text, IntPtr owner)
        {
            if (text == null) return false;
            bool opened = false;
            for (int i = 0; i < 25 && !opened; i++)
            {
                opened = OpenClipboard(owner);
                if (!opened) Thread.Sleep(12);
            }
            if (!opened) return false;
            try
            {
                EmptyClipboard();
                byte[] bytes = Encoding.Unicode.GetBytes(text + "\0");
                IntPtr h = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)(uint)bytes.Length);
                if (h == IntPtr.Zero) return false;
                IntPtr p = GlobalLock(h);
                if (p == IntPtr.Zero) return false;
                try { Marshal.Copy(bytes, 0, p, bytes.Length); }
                finally { GlobalUnlock(h); }
                if (SetClipboardData(CF_UNICODETEXT, h) == IntPtr.Zero) return false;
                return true;
            }
            catch { return false; }
            finally { CloseClipboard(); }
        }
    }
}
