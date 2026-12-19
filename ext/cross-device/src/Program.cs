using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace SuperClip.Sync
{
    internal static class Program
    {
        private const string MutexName = "SuperClipboardSync_SingleInstance_v1";
        private const int DefaultPort = 28463;

        [STAThread]
        private static int Main(string[] args)
        {
            // Must run before any window handle is created (ClipboardMonitor creates one early).
            Native.SetDpiAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

            int port = DefaultPort;
            int ttlSec = 300;
            string token = null;
            string host = null;
            bool headless = false;
            string qrText = null;
            string qrPng = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--version") { Console.WriteLine("SuperClipboard Sync v" + BuildInfo.Version); return 0; }
                else if (a == "--headless") headless = true;
                else if (a == "--port" && i + 1 < args.Length) int.TryParse(args[++i], out port);
                else if (a == "--ttl" && i + 1 < args.Length) int.TryParse(args[++i], out ttlSec);
                else if (a == "--token" && i + 1 < args.Length) token = args[++i];
                else if (a == "--host" && i + 1 < args.Length) host = args[++i];
                else if (a == "--qr" && i + 1 < args.Length) qrText = args[++i];
                else if (a == "--qr-png" && i + 2 < args.Length) { qrText = args[++i]; qrPng = args[++i]; }
            }

            if (qrText != null)
            {
                bool[,] m = QrCode.Encode(qrText, QrCode.EccMedium);
                if (qrPng != null)
                {
                    using (Bitmap bmp = QrCode.RenderMatrix(m, 6, 4)) bmp.Save(qrPng, ImageFormat.Png);
                    Console.WriteLine("wrote " + qrPng);
                }
                else
                {
                    // 0/1 only: ASCII, safe even without a console (winexe)
                    Console.Write(QrCode.DumpMatrix(m));
                }
                return 0;
            }

            bool created;
            using (Mutex mutex = new Mutex(true, MutexName, out created))
            {
                if (!created)
                {
                    if (!headless)
                    {
                        MessageBox.Show("超级剪切板 · 跨设备同步已在运行。", "超级剪切板", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    return 0;
                }

                if (token == null) token = RandomToken();
                if (ttlSec < 1) ttlSec = 1;
                int ttlMs = ttlSec * 1000;

                ItemStore store = new ItemStore(ttlMs);
                ClipboardMonitor monitor = new ClipboardMonitor();

                List<IPAddress> binds;
                try { binds = ResolveBinds(host); }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex.Message);
                    return 2;
                }

                HttpServer server = null;
                SyncForm form = null;
                try
                {
                    server = new HttpServer(binds, port, token, store,
                        delegate(string t) { return Native.SetClipboardText(t, monitor.Handle); },
                        delegate(string t) { if (form != null) form.NotifyPhoneSend(t); },
                        ttlMs);
                }
                catch (Exception ex)
                {
                    if (!headless)
                    {
                        MessageBox.Show("无法启动跨设备同步：\n" + ex.Message, "超级剪切板 · 跨设备同步", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    else Console.Error.WriteLine(ex.Message);
                    monitor.Dispose();
                    return 1;
                }

                monitor.TextCopied += delegate(string t)
                {
                    store.Add(t);
                    if (form != null) form.NotifyPcCopy(t);
                };
                server.Start();

                string stateFile = WriteStateFile(server, token, ttlMs, headless);
                Console.WriteLine("listening " + string.Join(" ", server.Urls.ToArray()));

                int exitCode = 0;
                if (headless)
                {
                    Application.Run(new ApplicationContext());
                }
                else
                {
                    form = new SyncForm(server, store, token, monitor.Handle);
                    // phone -> PC sends: keep the form's status label in sync
                    form.FormClosed += delegate { server.Stop(); monitor.Dispose(); };
                    Application.Run(form);
                }

                try { server.Stop(); } catch { }
                try { monitor.Dispose(); } catch { }
                try { if (stateFile != null && File.Exists(stateFile)) File.Delete(stateFile); } catch { }
                return exitCode;
            }
        }

        private static string RandomToken()
        {
            byte[] b = new byte[16];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider()) rng.GetBytes(b);
            StringBuilder sb = new StringBuilder(32);
            for (int i = 0; i < b.Length; i++) sb.Append(b[i].ToString("x2"));
            return sb.ToString();
        }

        private static List<IPAddress> ResolveBinds(string host)
        {
            List<IPAddress> res = new List<IPAddress>();
            if (!string.IsNullOrEmpty(host))
            {
                if (host == "loopback") res.Add(IPAddress.Loopback);
                else if (host == "any") res.Add(IPAddress.Any);
                else
                {
                    IPAddress ip;
                    if (!IPAddress.TryParse(host, out ip)) throw new ArgumentException("--host 需要 IP 地址、loopback 或 any");
                    res.Add(ip);
                }
                return res;
            }
            List<KeyValuePair<int, IPAddress>> scored = new List<KeyValuePair<int, IPAddress>>();
            foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                bool virtualAdapter = IsVirtualAdapter(ni);
                bool hasGateway = false;
                foreach (GatewayIPAddressInformation g in ni.GetIPProperties().GatewayAddresses)
                {
                    if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) hasGateway = true;
                }
                foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    byte[] b = ua.Address.GetAddressBytes();
                    if (b[0] == 169 && b[1] == 254) continue;   // APIPA
                    int score = 0;
                    if (virtualAdapter) score += 50;
                    if (hasGateway) score -= 20;
                    if (IsPrivate(b)) score += 5;
                    scored.Add(new KeyValuePair<int, IPAddress>(score, ua.Address));
                }
            }
            scored.Sort(delegate(KeyValuePair<int, IPAddress> a, KeyValuePair<int, IPAddress> b)
            {
                int c = a.Key.CompareTo(b.Key);
                if (c != 0) return c;
                return a.Value.ToString().CompareTo(b.Value.ToString());
            });
            for (int i = 0; i < scored.Count; i++) res.Add(scored[i].Value);
            if (res.Count == 0) res.Add(IPAddress.Loopback);
            return res;
        }

        private static bool IsVirtualAdapter(NetworkInterface ni)
        {
            string s = (ni.Name + " " + ni.Description).ToLowerInvariant();
            string[] keys = new string[] {
                "hyper-v", "vethernet", "vmware", "virtualbox", "docker", "wsl", "tailscale",
                "tap-windows", "plcsim", "bluetooth", "zerotier", "vpn", "loopback", "pseudo", "virtual"
            };
            for (int i = 0; i < keys.Length; i++) if (s.IndexOf(keys[i], StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        private static bool IsPrivate(byte[] b)
        {
            if (b[0] == 10) return true;
            if (b[0] == 192 && b[1] == 168) return true;
            if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
            return false;
        }

        private static string WriteStateFile(HttpServer server, string token, int ttlMs, bool headless)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SuperClipboard", "sync");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "state.json");
                StringBuilder sb = new StringBuilder();
                sb.Append("{\"pid\":").Append(System.Diagnostics.Process.GetCurrentProcess().Id);
                sb.Append(",\"port\":").Append(server.Port);
                sb.Append(",\"token\":\"").Append(token).Append("\"");
                sb.Append(",\"ttlMs\":").Append(ttlMs);
                sb.Append(",\"headless\":").Append(headless ? "true" : "false");
                sb.Append(",\"version\":\"").Append(BuildInfo.Version).Append("\"");
                sb.Append(",\"urls\":[");
                for (int i = 0; i < server.Urls.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append('"').Append(server.Urls[i]).Append('"');
                }
                sb.Append("]}");
                File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
                return file;
            }
            catch { return null; }
        }
    }
}
