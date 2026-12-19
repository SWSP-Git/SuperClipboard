using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace SuperClip
{
    internal class ClipItem
    {
        public string Id;
        public long TimeMs;
        public string Type;      // text / image / files
        public long Size;
        public string Hash;
        public string Source;
        public bool Pinned;
        public bool HasHtml;
        public string Preview;
        public int Chars;
        public int ImgW;
        public int ImgH;
        public int FileCount;
        public string Dir;

        // runtime only
        public Bitmap Thumb;
        public string TextCache;
        public bool TextLoaded;

        public string TimeText()
        {
            DateTime t = FromMs(TimeMs).ToLocalTime();
            DateTime now = DateTime.Now;
            TimeSpan d = now - t;
            if (d.TotalSeconds < 60) return "刚刚";
            if (d.TotalMinutes < 60) return ((int)d.TotalMinutes) + " 分钟前";
            if (t.Date == now.Date) return ((int)d.TotalHours) + " 小时前";
            if (t.Date == now.Date.AddDays(-1)) return "昨天 " + t.ToString("HH:mm");
            if (t.Year == now.Year) return t.ToString("MM-dd HH:mm");
            return t.ToString("yyyy-MM-dd HH:mm");
        }

        public static DateTime FromMs(long ms)
        {
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms);
        }
    }

    internal class Storage
    {
        public readonly object Sync = new object();
        public string RootDir;
        public string ItemsDir;
        public List<ClipItem> Items = new List<ClipItem>();
        private Config _cfg;
        private Random _rnd = new Random();

        public Storage(string rootDir, Config cfg)
        {
            RootDir = rootDir;
            ItemsDir = Path.Combine(rootDir, "items");
            _cfg = cfg;
        }

        public int Count
        {
            get { lock (Sync) { return Items.Count; } }
        }

        public void Load()
        {
            lock (Sync)
            {
                Directory.CreateDirectory(ItemsDir);
                Items.Clear();
                Dictionary<string, ClipItem> byHash = new Dictionary<string, ClipItem>();
                List<ClipItem> noHash = new List<ClipItem>();
                foreach (string d in Directory.GetDirectories(ItemsDir))
                {
                    ClipItem it = ReadMeta(d);
                    if (it == null) continue;
                    if (string.IsNullOrEmpty(it.Hash)) { noHash.Add(it); continue; }
                    ClipItem old;
                    if (byHash.TryGetValue(it.Hash, out old))
                    {
                        if (it.TimeMs > old.TimeMs) byHash[it.Hash] = it;
                    }
                    else byHash[it.Hash] = it;
                }
                Items.AddRange(byHash.Values);
                Items.AddRange(noHash);
                SortLocked();
                PruneLocked();
            }
        }

        public ClipItem SaveText(string text, string html, string source)
        {
            if (text == null) return null;
            if (text.Trim().Length == 0) return null;
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            long max = (long)_cfg.MaxTextMB * 1024 * 1024;
            if (bytes.Length > max)
            {
                Log.Write("skip text: " + bytes.Length + " bytes > limit " + max);
                return null;
            }
            string hash = HashOf("text\0", bytes);
            lock (Sync)
            {
                ClipItem ex = FindByHashLocked(hash);
                if (ex != null)
                {
                    ex.TimeMs = NowMs();
                    if (!string.IsNullOrEmpty(source)) ex.Source = source;
                    if (!string.IsNullOrEmpty(html) && html.Length > 16)
                    {
                        try
                        {
                            File.WriteAllText(Path.Combine(ex.Dir, "content.html"), html, new UTF8Encoding(false));
                            ex.HasHtml = true;
                        }
                        catch { }
                    }
                    WriteMeta(ex);
                    MoveTopLocked(ex);
                    return ex;
                }
                ClipItem it = NewItemLocked("text", bytes, hash, source);
                it.Preview = MakePreview(text, 600);
                it.Chars = text.Length;
                File.WriteAllBytes(Path.Combine(it.Dir, "content.txt"), bytes);
                if (!string.IsNullOrEmpty(html) && html.Length > 16)
                {
                    File.WriteAllText(Path.Combine(it.Dir, "content.html"), html, new UTF8Encoding(false));
                    it.HasHtml = true;
                }
                WriteMeta(it);
                if (bytes.Length <= 256 * 1024) { it.TextCache = text; it.TextLoaded = true; }
                Items.Insert(0, it);
                PruneLocked();
                return it;
            }
        }

        public ClipItem SaveImage(byte[] png, int w, int h, string source)
        {
            if (png == null || png.Length == 0) return null;
            long max = (long)_cfg.MaxImageMB * 1024 * 1024;
            if (png.Length > max)
            {
                Log.Write("skip image: " + png.Length + " bytes > limit " + max);
                return null;
            }
            string hash = HashOf("image\0", png);
            lock (Sync)
            {
                ClipItem ex = FindByHashLocked(hash);
                if (ex != null)
                {
                    ex.TimeMs = NowMs();
                    if (!string.IsNullOrEmpty(source)) ex.Source = source;
                    WriteMeta(ex);
                    MoveTopLocked(ex);
                    return ex;
                }
                ClipItem it = NewItemLocked("image", png, hash, source);
                it.ImgW = w;
                it.ImgH = h;
                it.Preview = "图片 " + w + "×" + h;
                File.WriteAllBytes(Path.Combine(it.Dir, "content.png"), png);
                byte[] thumb = MakeThumbPng(png, 160);
                if (thumb != null) File.WriteAllBytes(Path.Combine(it.Dir, "thumb.png"), thumb);
                WriteMeta(it);
                Items.Insert(0, it);
                PruneLocked();
                return it;
            }
        }

        public ClipItem SaveFiles(string[] files, string source)
        {
            if (files == null || files.Length == 0) return null;
            string text = string.Join("\r\n", files);
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            long max = (long)_cfg.MaxTextMB * 1024 * 1024;
            if (bytes.Length > max) { Log.Write("skip files list: too long"); return null; }
            string hash = HashOf("files\0", bytes);
            lock (Sync)
            {
                ClipItem ex = FindByHashLocked(hash);
                if (ex != null)
                {
                    ex.TimeMs = NowMs();
                    if (!string.IsNullOrEmpty(source)) ex.Source = source;
                    WriteMeta(ex);
                    MoveTopLocked(ex);
                    return ex;
                }
                ClipItem it = NewItemLocked("files", bytes, hash, source);
                it.FileCount = files.Length;
                StringBuilder pv = new StringBuilder();
                pv.Append(files.Length).Append(" 个文件");
                int show = Math.Min(files.Length, 3);
                for (int i = 0; i < show; i++)
                {
                    pv.Append(i == 0 ? " · " : "、");
                    string name = null;
                    try { name = Path.GetFileName(files[i]); } catch { }
                    if (string.IsNullOrEmpty(name)) name = files[i];
                    pv.Append(name);
                }
                if (files.Length > show) pv.Append(" 等");
                it.Preview = pv.ToString();
                File.WriteAllBytes(Path.Combine(it.Dir, "content.txt"), bytes);
                WriteMeta(it);
                Items.Insert(0, it);
                PruneLocked();
                return it;
            }
        }

        public void TogglePin(ClipItem it)
        {
            lock (Sync)
            {
                it.Pinned = !it.Pinned;
                WriteMeta(it);
            }
        }

        public void Delete(ClipItem it)
        {
            lock (Sync)
            {
                int idx = Items.IndexOf(it);
                if (idx < 0) return;
                RemoveAtLocked(idx);
            }
        }

        public int ClearUnpinned()
        {
            lock (Sync)
            {
                int n = 0;
                for (int i = Items.Count - 1; i >= 0; i--)
                {
                    if (!Items[i].Pinned) { RemoveAtLocked(i); n++; }
                }
                return n;
            }
        }

        public string GetText(ClipItem it)
        {
            lock (Sync)
            {
                if (it.TextLoaded) return it.TextCache;
                string s = null;
                try { s = File.ReadAllText(PayloadPath(it), Encoding.UTF8); } catch { }
                if (it.Size <= 256 * 1024) { it.TextCache = s; it.TextLoaded = true; }
                return s;
            }
        }

        public string GetHtml(ClipItem it)
        {
            try
            {
                string p = Path.Combine(it.Dir, "content.html");
                if (!File.Exists(p)) return null;
                return File.ReadAllText(p, Encoding.UTF8);
            }
            catch { return null; }
        }

        public byte[] GetPng(ClipItem it)
        {
            try { return File.ReadAllBytes(Path.Combine(it.Dir, "content.png")); }
            catch { return null; }
        }

        public string[] GetFiles(ClipItem it)
        {
            try
            {
                string p = PayloadPath(it);
                if (!File.Exists(p)) return null;
                return File.ReadAllLines(p, Encoding.UTF8);
            }
            catch { return null; }
        }

        public string PayloadPath(ClipItem it)
        {
            string name = it.Type == "image" ? "content.png" : "content.txt";
            return Path.Combine(it.Dir, name);
        }

        // ---------- internals ----------

        private ClipItem NewItemLocked(string type, byte[] payload, string hash, string source)
        {
            Directory.CreateDirectory(ItemsDir);
            string id = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + _rnd.Next(0x10000).ToString("x4");
            while (Directory.Exists(Path.Combine(ItemsDir, id))) id = id + "x";
            string dir = Path.Combine(ItemsDir, id);
            Directory.CreateDirectory(dir);
            ClipItem it = new ClipItem();
            it.Id = id;
            it.Dir = dir;
            it.Type = type;
            it.Size = payload.Length;
            it.Hash = hash;
            it.Source = source ?? "";
            it.TimeMs = NowMs();
            return it;
        }

        private ClipItem FindByHashLocked(string hash)
        {
            for (int i = 0; i < Items.Count; i++)
            {
                if (Items[i].Hash == hash) return Items[i];
            }
            return null;
        }

        private void MoveTopLocked(ClipItem it)
        {
            Items.Remove(it);
            Items.Insert(0, it);
        }

        private void SortLocked()
        {
            Items.Sort(delegate(ClipItem a, ClipItem b)
            {
                int c = b.TimeMs.CompareTo(a.TimeMs);
                if (c != 0) return c;
                return string.CompareOrdinal(b.Id, a.Id);
            });
        }

        private void PruneLocked()
        {
            if (_cfg.RetainDays > 0)
            {
                long cutoff = NowMs() - (long)_cfg.RetainDays * 86400000L;
                for (int i = Items.Count - 1; i >= 0; i--)
                {
                    if (!Items[i].Pinned && Items[i].TimeMs < cutoff) RemoveAtLocked(i);
                }
            }
            while (Items.Count > _cfg.MaxItems)
            {
                int k = LastUnpinnedLocked();
                if (k < 0) break;
                RemoveAtLocked(k);
            }
            if (_cfg.MaxTotalMB > 0)
            {
                long limit = (long)_cfg.MaxTotalMB * 1024 * 1024;
                long total = 0;
                for (int i = 0; i < Items.Count; i++) total += Items[i].Size;
                while (total > limit)
                {
                    int k = LastUnpinnedLocked();
                    if (k < 0) break;
                    total -= Items[k].Size;
                    RemoveAtLocked(k);
                }
            }
        }

        private int LastUnpinnedLocked()
        {
            for (int i = Items.Count - 1; i >= 0; i--)
            {
                if (!Items[i].Pinned) return i;
            }
            return -1;
        }

        private void RemoveAtLocked(int i)
        {
            ClipItem it = Items[i];
            Items.RemoveAt(i);
            try { if (it.Thumb != null) { it.Thumb.Dispose(); it.Thumb = null; } } catch { }
            try
            {
                string full = Path.GetFullPath(it.Dir);
                string root = Path.GetFullPath(ItemsDir) + Path.DirectorySeparatorChar;
                if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && Directory.Exists(full))
                    Directory.Delete(full, true);
            }
            catch { }
        }

        private ClipItem ReadMeta(string dir)
        {
            string meta = Path.Combine(dir, "meta.ini");
            if (!File.Exists(meta)) return null;
            try
            {
                Dictionary<string, string> kv = new Dictionary<string, string>();
                foreach (string raw in File.ReadAllLines(meta, Encoding.UTF8))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    kv[raw.Substring(0, eq).Trim()] = raw.Substring(eq + 1);
                }
                ClipItem it = new ClipItem();
                it.Dir = dir;
                it.Id = Path.GetFileName(dir);
                it.TimeMs = ParseLong(Get(kv, "time"), 0);
                it.Type = Get(kv, "type");
                it.Size = ParseLong(Get(kv, "size"), 0);
                it.Hash = Get(kv, "hash");
                it.Source = FromB64(Get(kv, "source"));
                it.Pinned = Get(kv, "pinned") == "1";
                it.HasHtml = Get(kv, "html") == "1";
                it.Preview = FromB64(Get(kv, "preview"));
                it.Chars = (int)ParseLong(Get(kv, "chars"), 0);
                it.ImgW = (int)ParseLong(Get(kv, "w"), 0);
                it.ImgH = (int)ParseLong(Get(kv, "h"), 0);
                it.FileCount = (int)ParseLong(Get(kv, "files"), 0);
                if (string.IsNullOrEmpty(it.Type) || string.IsNullOrEmpty(it.Hash)) return null;
                if (it.Type != "text" && it.Type != "image" && it.Type != "files") return null;
                if (!File.Exists(PayloadPath(it))) return null;
                return it;
            }
            catch { return null; }
        }

        private void WriteMeta(ClipItem it)
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("ver=1");
                sb.AppendLine("time=" + it.TimeMs.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("type=" + it.Type);
                sb.AppendLine("size=" + it.Size.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("hash=" + it.Hash);
                sb.AppendLine("source=" + ToB64(it.Source ?? ""));
                sb.AppendLine("pinned=" + (it.Pinned ? "1" : "0"));
                sb.AppendLine("html=" + (it.HasHtml ? "1" : "0"));
                sb.AppendLine("preview=" + ToB64(it.Preview ?? ""));
                sb.AppendLine("chars=" + it.Chars.ToString(CultureInfo.InvariantCulture));
                if (it.Type == "image")
                {
                    sb.AppendLine("w=" + it.ImgW.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("h=" + it.ImgH.ToString(CultureInfo.InvariantCulture));
                }
                if (it.Type == "files") sb.AppendLine("files=" + it.FileCount.ToString(CultureInfo.InvariantCulture));
                string dst = Path.Combine(it.Dir, "meta.ini");
                string tmp = Path.Combine(it.Dir, "meta.tmp");
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                for (int attempt = 0; attempt < 10; attempt++)
                {
                    try
                    {
                        File.Copy(tmp, dst, true);
                        break;
                    }
                    catch (IOException)
                    {
                        if (attempt == 9) throw;
                        Thread.Sleep(15);
                    }
                }
                try { File.Delete(tmp); } catch { }
            }
            catch (Exception ex) { Log.Write("WriteMeta: " + ex.Message); }
        }

        private static string Get(Dictionary<string, string> kv, string key)
        {
            string v;
            return kv.TryGetValue(key, out v) ? v : null;
        }

        private static long ParseLong(string s, long def)
        {
            long n;
            if (string.IsNullOrEmpty(s)) return def;
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
            return def;
        }

        private static string ToB64(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(s));
        }

        private static string FromB64(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(s)); }
            catch { return ""; }
        }

        private static string HashOf(string prefix, byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] p = Encoding.UTF8.GetBytes(prefix);
                sha.TransformBlock(p, 0, p.Length, null, 0);
                sha.TransformFinalBlock(data, 0, data.Length);
                byte[] h = sha.Hash;
                StringBuilder sb = new StringBuilder(h.Length * 2);
                for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        private static long NowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        public static string MakePreview(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "";
            StringBuilder sb = new StringBuilder();
            int limit = max * 2;
            int n = Math.Min(text.Length, limit);
            bool lastSpace = false;
            bool truncated = text.Length > n;
            for (int i = 0; i < n; i++)
            {
                char c = text[i];
                if (c == '\r') continue;
                if (c == '\n' || c == '\t' || c == ' ') { if (!lastSpace) { sb.Append(' '); lastSpace = true; } continue; }
                if (char.IsControl(c)) continue;
                sb.Append(c);
                lastSpace = false;
                if (sb.Length >= max) { truncated = true; break; }
            }
            string s = sb.ToString().Trim();
            if (truncated && s.Length > 0) s += "…";
            return s;
        }

        public static byte[] MakeThumbPng(byte[] png, int max)
        {
            try
            {
                using (MemoryStream ms = new MemoryStream(png))
                using (Image src = Image.FromStream(ms))
                {
                    int w = src.Width, h = src.Height;
                    double k = Math.Min((double)max / w, (double)max / h);
                    if (k > 1) k = 1;
                    int tw = Math.Max(1, (int)Math.Round(w * k));
                    int th = Math.Max(1, (int)Math.Round(h * k));
                    using (Bitmap b = new Bitmap(tw, th, PixelFormat.Format32bppArgb))
                    using (Graphics g = Graphics.FromImage(b))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.SmoothingMode = SmoothingMode.HighQuality;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.Clear(Color.Transparent);
                        g.DrawImage(src, new Rectangle(0, 0, tw, th));
                        using (MemoryStream o = new MemoryStream())
                        {
                            b.Save(o, ImageFormat.Png);
                            return o.ToArray();
                        }
                    }
                }
            }
            catch { return null; }
        }
    }

    internal static class Log
    {
        private static readonly object _lock = new object();
        public static string FilePath;

        public static void Write(string msg)
        {
            try
            {
                lock (_lock)
                {
                    if (string.IsNullOrEmpty(FilePath)) return;
                    try
                    {
                        FileInfo fi = new FileInfo(FilePath);
                        if (fi.Exists && fi.Length > 1024 * 1024)
                        {
                            byte[] all = File.ReadAllBytes(FilePath);
                            int keep = 200 * 1024;
                            int start = Math.Max(0, all.Length - keep);
                            while (start < all.Length && all[start] != (byte)'\n') start++;
                            byte[] tail = new byte[all.Length - start];
                            Buffer.BlockCopy(all, start, tail, 0, tail.Length);
                            File.WriteAllBytes(FilePath, tail);
                        }
                    }
                    catch { }
                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg + "\r\n";
                    File.AppendAllText(FilePath, line, new UTF8Encoding(false));
                }
            }
            catch { }
        }
    }
}
