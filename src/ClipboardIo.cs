using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace SuperClip
{
    internal static class ClipboardIo
    {
        public static readonly uint FmtHtml = Native.RegisterClipboardFormat("HTML Format");
        public static readonly uint FmtPng = Native.RegisterClipboardFormat("PNG");
        public static readonly uint FmtExclude = Native.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
        public static readonly uint FmtViewerIgnore = Native.RegisterClipboardFormat("Clipboard Viewer Ignore");
        public static readonly uint FmtCanInclude = Native.RegisterClipboardFormat("CanIncludeInClipboardHistory");

        public static bool OpenWithRetry(IntPtr owner, int attempts)
        {
            for (int i = 0; i < attempts; i++)
            {
                if (Native.OpenClipboard(owner)) return true;
                Thread.Sleep(12);
            }
            return false;
        }

        // Must be called while the clipboard is open.
        public static bool IsPrivacyBlocked()
        {
            if (Native.IsClipboardFormatAvailable(FmtExclude)) return true;
            if (Native.IsClipboardFormatAvailable(FmtViewerIgnore)) return true;
            if (Native.IsClipboardFormatAvailable(FmtCanInclude))
            {
                IntPtr h = Native.GetClipboardData(FmtCanInclude);
                if (h != IntPtr.Zero)
                {
                    IntPtr p = Native.GlobalLock(h);
                    if (p != IntPtr.Zero)
                    {
                        int v = Marshal.ReadInt32(p);
                        Native.GlobalUnlock(h);
                        if (v == 0) return true;
                    }
                }
            }
            return false;
        }

        private static byte[] ReadBytes(uint fmt)
        {
            IntPtr h = Native.GetClipboardData(fmt);
            if (h == IntPtr.Zero) return null;
            ulong n = Native.GlobalSize(h).ToUInt64();
            if (n == 0 || n > (ulong)int.MaxValue) return null;
            IntPtr p = Native.GlobalLock(h);
            if (p == IntPtr.Zero) return null;
            try
            {
                byte[] data = new byte[(int)n];
                Marshal.Copy(p, data, 0, (int)n);
                return data;
            }
            finally { Native.GlobalUnlock(h); }
        }

        public static string ReadUnicodeText()
        {
            IntPtr h = Native.GetClipboardData(Native.CF_UNICODETEXT);
            if (h == IntPtr.Zero) return null;
            ulong size = Native.GlobalSize(h).ToUInt64();
            int maxChars = (int)(size / 2);
            if (maxChars <= 0) return null;
            IntPtr p = Native.GlobalLock(h);
            if (p == IntPtr.Zero) return null;
            try
            {
                int len = 0;
                while (len < maxChars)
                {
                    if (Marshal.ReadInt16(p, len * 2) == 0) break;
                    len++;
                }
                return Marshal.PtrToStringUni(p, len);
            }
            finally { Native.GlobalUnlock(h); }
        }

        public static string ReadHtml()
        {
            byte[] b = ReadBytes(FmtHtml);
            if (b == null || b.Length == 0) return null;
            int len = b.Length;
            while (len > 0 && b[len - 1] == 0) len--;
            try { return Encoding.UTF8.GetString(b, 0, len); }
            catch { return null; }
        }

        public static string[] ReadFiles()
        {
            IntPtr h = Native.GetClipboardData(Native.CF_HDROP);
            if (h == IntPtr.Zero) return null;
            uint count = Native.DragQueryFile(h, 0xFFFFFFFF, null, 0);
            if (count == 0 || count > 4000) return null;
            List<string> list = new List<string>();
            for (uint i = 0; i < count; i++)
            {
                uint len = Native.DragQueryFile(h, i, null, 0);
                if (len == 0 || len > 32767) continue;
                StringBuilder sb = new StringBuilder((int)len + 2);
                Native.DragQueryFile(h, i, sb, (uint)sb.Capacity);
                list.Add(sb.ToString());
            }
            return list.ToArray();
        }

        public static byte[] ReadImage(out int w, out int h)
        {
            w = 0;
            h = 0;
            if (Native.IsClipboardFormatAvailable(FmtPng))
            {
                byte[] png = ReadBytes(FmtPng);
                if (png != null && png.Length > 8)
                {
                    try
                    {
                        using (Bitmap b = new Bitmap(new MemoryStream(png)))
                        {
                            w = b.Width;
                            h = b.Height;
                            return png;
                        }
                    }
                    catch { }
                }
            }
            uint[] dibFormats = new uint[] { Native.CF_DIBV5, Native.CF_DIB };
            for (int k = 0; k < dibFormats.Length; k++)
            {
                if (!Native.IsClipboardFormatAvailable(dibFormats[k])) continue;
                byte[] dib = ReadBytes(dibFormats[k]);
                if (dib == null) continue;
                byte[] bmp = DibToBmp(dib);
                if (bmp == null) continue;
                try
                {
                    using (Bitmap b = new Bitmap(new MemoryStream(bmp)))
                    {
                        w = b.Width;
                        h = b.Height;
                        using (MemoryStream ms = new MemoryStream())
                        {
                            b.Save(ms, ImageFormat.Png);
                            return ms.ToArray();
                        }
                    }
                }
                catch { }
            }
            if (Native.IsClipboardFormatAvailable(Native.CF_BITMAP))
            {
                IntPtr hb = Native.GetClipboardData(Native.CF_BITMAP);
                if (hb != IntPtr.Zero)
                {
                    try
                    {
                        using (Bitmap src = Image.FromHbitmap(hb))
                        using (Bitmap clone = new Bitmap(src))
                        {
                            w = clone.Width;
                            h = clone.Height;
                            using (MemoryStream ms = new MemoryStream())
                            {
                                clone.Save(ms, ImageFormat.Png);
                                return ms.ToArray();
                            }
                        }
                    }
                    catch { }
                }
            }
            return null;
        }

        private static byte[] DibToBmp(byte[] dib)
        {
            if (dib == null || dib.Length < 40) return null;
            int hdrSize = BitConverter.ToInt32(dib, 0);
            int offBits;
            if (hdrSize == 12)
            {
                // BITMAPCOREHEADER
                int bpp = BitConverter.ToInt16(dib, 10);
                int colors = bpp <= 8 ? (1 << bpp) : 0;
                offBits = 14 + 12 + colors * 3;
            }
            else
            {
                if (dib.Length < hdrSize) return null;
                int bpp = BitConverter.ToInt16(dib, 14);
                int clrUsed = BitConverter.ToInt32(dib, 32);
                int colors = clrUsed != 0 ? clrUsed : (bpp <= 8 ? (1 << bpp) : 0);
                offBits = 14 + hdrSize + colors * 4;
            }
            byte[] bmp = new byte[14 + dib.Length];
            bmp[0] = 0x42;
            bmp[1] = 0x4D;
            WriteInt32(bmp, 2, bmp.Length);
            WriteInt32(bmp, 10, offBits);
            Buffer.BlockCopy(dib, 0, bmp, 14, dib.Length);
            return bmp;
        }

        private static byte[] PngToDib(byte[] png)
        {
            try
            {
                using (MemoryStream ms = new MemoryStream(png))
                using (Bitmap b = new Bitmap(ms))
                using (MemoryStream o = new MemoryStream())
                {
                    b.Save(o, ImageFormat.Bmp);
                    byte[] bmp = o.ToArray();
                    if (bmp.Length <= 14) return null;
                    byte[] dib = new byte[bmp.Length - 14];
                    Buffer.BlockCopy(bmp, 14, dib, 0, dib.Length);
                    return dib;
                }
            }
            catch { return null; }
        }

        private static byte[] BuildDropFiles(string[] files)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < files.Length; i++)
            {
                if (string.IsNullOrEmpty(files[i])) continue;
                sb.Append(files[i]).Append('\0');
            }
            sb.Append('\0');
            byte[] paths = Encoding.Unicode.GetBytes(sb.ToString());
            byte[] buf = new byte[20 + paths.Length];
            WriteInt32(buf, 0, 20);   // DROPFILES.pFiles
            WriteInt32(buf, 4, 0);    // pt.x
            WriteInt32(buf, 8, 0);    // pt.y
            WriteInt32(buf, 12, 0);   // fNC
            WriteInt32(buf, 16, 1);   // fWide
            Buffer.BlockCopy(paths, 0, buf, 20, paths.Length);
            return buf;
        }

        private static bool SetBytes(uint fmt, byte[] data)
        {
            if (data == null || data.Length == 0) return false;
            IntPtr h = Native.GlobalAlloc(Native.GMEM_MOVEABLE, (UIntPtr)data.Length);
            if (h == IntPtr.Zero) return false;
            IntPtr p = Native.GlobalLock(h);
            if (p == IntPtr.Zero) { Native.GlobalFree(h); return false; }
            Marshal.Copy(data, 0, p, data.Length);
            Native.GlobalUnlock(h);
            if (Native.SetClipboardData(fmt, h) == IntPtr.Zero)
            {
                Native.GlobalFree(h);
                return false;
            }
            return true;
        }

        // Plain text only (no HTML/RTF): used for multi-item joined paste.
        public static bool WriteText(string text, IntPtr owner, out string err)
        {
            err = null;
            if (text == null) { err = "没有可粘贴的文本"; return false; }
            if (!OpenWithRetry(owner, 25)) { err = "剪贴板被其他程序占用"; return false; }
            try
            {
                Native.EmptyClipboard();
                bool any = SetBytes(Native.CF_UNICODETEXT, Encoding.Unicode.GetBytes(text + "\0"));
                try { any |= SetBytes(Native.CF_TEXT, Encoding.Default.GetBytes(text + "\0")); }
                catch { }
                if (!any) { err = "写入剪贴板失败"; return false; }
                return true;
            }
            catch (Exception ex)
            {
                err = ex.Message;
                Log.Write("clipboard writeText: " + ex);
                return false;
            }
            finally
            {
                Native.CloseClipboard();
            }
        }

        public static bool Write(ClipItem it, bool plainOnly, IntPtr owner, Storage store, out string err)
        {
            err = null;
            if (!OpenWithRetry(owner, 25)) { err = "剪贴板被其他程序占用"; return false; }
            try
            {
                Native.EmptyClipboard();
                bool any = false;
                if (it.Type == "text")
                {
                    string text = store.GetText(it);
                    if (text == null) { err = "读取文本内容失败"; return false; }
                    any |= SetBytes(Native.CF_UNICODETEXT, Encoding.Unicode.GetBytes(text + "\0"));
                    try
                    {
                        byte[] ansi = Encoding.Default.GetBytes(text + "\0");
                        any |= SetBytes(Native.CF_TEXT, ansi);
                    }
                    catch { }
                    if (!plainOnly && it.HasHtml)
                    {
                        string html = store.GetHtml(it);
                        if (!string.IsNullOrEmpty(html))
                            any |= SetBytes(FmtHtml, Encoding.UTF8.GetBytes(html));
                    }
                }
                else if (it.Type == "image")
                {
                    byte[] png = store.GetPng(it);
                    if (png == null) { err = "读取图片失败"; return false; }
                    any |= SetBytes(FmtPng, png);
                    byte[] dib = PngToDib(png);
                    if (dib != null) any |= SetBytes(Native.CF_DIB, dib);
                }
                else if (it.Type == "files")
                {
                    string[] files = store.GetFiles(it);
                    if (files == null || files.Length == 0) { err = "读取文件列表失败"; return false; }
                    any |= SetBytes(Native.CF_HDROP, BuildDropFiles(files));
                }
                else
                {
                    err = "未知类型";
                    return false;
                }
                if (!any) { err = "写入剪贴板失败"; return false; }
                return true;
            }
            catch (Exception ex)
            {
                err = ex.Message;
                Log.Write("clipboard write: " + ex);
                return false;
            }
            finally
            {
                Native.CloseClipboard();
            }
        }

        private static void WriteInt32(byte[] buf, int offset, int value)
        {
            buf[offset] = (byte)(value & 0xFF);
            buf[offset + 1] = (byte)((value >> 8) & 0xFF);
            buf[offset + 2] = (byte)((value >> 16) & 0xFF);
            buf[offset + 3] = (byte)((value >> 24) & 0xFF);
        }
    }
}
