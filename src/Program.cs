using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("超级剪切板")]
[assembly: AssemblyDescription("轻量级剪贴板历史管理工具")]
[assembly: AssemblyProduct("超级剪切板")]
// AssemblyVersion / AssemblyFileVersion / BuildInfo.Version 由 build.ps1 从 VERSION 生成到 obj\Version.g.cs

namespace SuperClip
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args != null && args.Length > 0)
            {
                if (args[0] == "--version")
                {
                    // ASCII only: safe to capture from cmd/PowerShell regardless of console code page
                    try { Console.WriteLine("SuperClipboard v" + BuildInfo.Version); } catch { }
                    return 0;
                }
                if (args[0] == "--dump") return Dump(args.Length > 1 ? args[1] : null);
                if (args[0] == "--post")
                {
                    // debug helper: --post <hex msg>  (8001 = toggle panel, 8002 = items changed)
                    int msg;
                    if (args.Length > 1 && int.TryParse(args[1], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out msg))
                    {
                        IntPtr h = FindMsgWindow();
                        if (h != IntPtr.Zero) { Native.PostMessage(h, msg, IntPtr.Zero, IntPtr.Zero); return 0; }
                        return 2;
                    }
                    return 3;
                }
            }

            bool created;
            using (Mutex mutex = new Mutex(true, "SuperClipboard_SingleInstance_v1", out created))
            {
                if (!created) return 0;
                try
                {
                    Native.SetDpiAware();
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    App app = new App();
                    Application.Run(app);
                }
                catch (Exception ex)
                {
                    try
                    {
                        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SuperClipboard");
                        Directory.CreateDirectory(root);
                        File.AppendAllText(Path.Combine(root, "app.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  fatal: " + ex + "\r\n", new UTF8Encoding(false));
                    }
                    catch { }
                    return 1;
                }
                finally
                {
                    GC.KeepAlive(mutex);
                }
            }
            return 0;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);
        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumProc lpEnumFunc, IntPtr lParam);
        private delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int maxCount);

        private static IntPtr FindMsgWindow()
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                StringBuilder sb = new StringBuilder(256);
                GetWindowText(h, sb, 256);
                if (sb.ToString() == "SuperClipboardMessageWindow") { found = h; return false; }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        private static int Dump(string outFile)
        {
            try { Console.OutputEncoding = Encoding.UTF8; } catch { }
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SuperClipboard");
            Config cfg = Config.Load(root);
            Storage st = new Storage(root, cfg);
            st.Load();
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("root=" + root);
            sb.AppendLine("items=" + st.Items.Count);
            foreach (ClipItem it in st.Items)
            {
                string pv = it.Preview ?? "";
                if (pv.Length > 70) pv = pv.Substring(0, 70);
                sb.AppendLine(it.Id + "\t" + it.Type + "\t" + it.Size + "\t" + it.Source + "\t" + (it.Pinned ? "1" : "0") + "\t" + it.Chars + "\t" + pv);
            }
            try { Console.Write(sb.ToString()); } catch { }
            if (!string.IsNullOrEmpty(outFile))
            {
                try { File.WriteAllText(outFile, sb.ToString(), new UTF8Encoding(false)); } catch { }
            }
            return 0;
        }
    }
}
