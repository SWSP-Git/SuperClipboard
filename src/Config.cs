using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace SuperClip
{
    internal class Config
    {
        public string RootDir;
        public string Hotkey = "Alt+V";
        public bool TakeOverWinV = false;
        public bool WinVOwned = false;
        public bool AutoPaste = true;
        public bool Startup = true;
        public int MaxItems = 1000;
        public int MaxTotalMB = 2048;
        public int RetainDays = 0;
        public int MaxTextMB = 32;
        public int MaxImageMB = 20;

        public static Config Load(string rootDir)
        {
            Config c = new Config();
            c.RootDir = rootDir;
            string path = Path.Combine(rootDir, "config.ini");
            bool existed = File.Exists(path);
            if (existed)
            {
                try
                {
                    foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                        string v = line.Substring(eq + 1).Trim();
                        if (k == "hotkey") c.Hotkey = v;
                        else if (k == "takeoverwinv") c.TakeOverWinV = ParseBool(v, false);
                        else if (k == "hookwinv") c.TakeOverWinV = ParseBool(v, false);
                        else if (k == "winvowned") c.WinVOwned = ParseBool(v, false);
                        else if (k == "autopaste") c.AutoPaste = ParseBool(v, true);
                        else if (k == "startup") c.Startup = ParseBool(v, true);
                        else if (k == "maxitems") c.MaxItems = ParseInt(v, 1000, 1, 100000);
                        else if (k == "maxtotalmb") c.MaxTotalMB = ParseInt(v, 2048, 0, 1048576);
                        else if (k == "retaindays") c.RetainDays = ParseInt(v, 0, 0, 36500);
                        else if (k == "maxtextmb") c.MaxTextMB = ParseInt(v, 32, 1, 512);
                        else if (k == "maximagemb") c.MaxImageMB = ParseInt(v, 20, 1, 512);
                    }
                }
                catch { }
            }
            if (!existed) { try { c.Save(); } catch { } }
            return c;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(RootDir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# 超级剪切板 配置（改动后需重启程序）");
                sb.AppendLine("hotkey=" + Hotkey);
                sb.AppendLine("takeOverWinV=" + (TakeOverWinV ? "1" : "0"));
                sb.AppendLine("winvOwned=" + (WinVOwned ? "1" : "0"));
                sb.AppendLine("autoPaste=" + (AutoPaste ? "1" : "0"));
                sb.AppendLine("startup=" + (Startup ? "1" : "0"));
                sb.AppendLine("maxItems=" + MaxItems.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("maxTotalMB=" + MaxTotalMB.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("retainDays=" + RetainDays.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("maxTextMB=" + MaxTextMB.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("maxImageMB=" + MaxImageMB.ToString(CultureInfo.InvariantCulture));
                string path = Path.Combine(RootDir, "config.ini");
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch { }
        }

        private static bool ParseBool(string v, bool def)
        {
            if (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) || v.Equals("yes", StringComparison.OrdinalIgnoreCase) || v.Equals("on", StringComparison.OrdinalIgnoreCase)) return true;
            if (v == "0" || v.Equals("false", StringComparison.OrdinalIgnoreCase) || v.Equals("no", StringComparison.OrdinalIgnoreCase) || v.Equals("off", StringComparison.OrdinalIgnoreCase)) return false;
            return def;
        }

        private static int ParseInt(string v, int def, int min, int max)
        {
            int n;
            if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return def;
            if (n < min) n = min;
            if (n > max) n = max;
            return n;
        }

        public static bool TryParseHotkey(string text, out uint mods, out uint vk)
        {
            mods = 0;
            vk = 0;
            if (string.IsNullOrEmpty(text)) return false;
            string[] parts = text.Split('+');
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                if (p.Length == 0) continue;
                string u = p.ToUpperInvariant();
                if (u == "CTRL" || u == "CONTROL") mods |= Native.MOD_CONTROL;
                else if (u == "ALT") mods |= Native.MOD_ALT;
                else if (u == "SHIFT") mods |= Native.MOD_SHIFT;
                else if (u == "WIN" || u == "WINDOWS") mods |= Native.MOD_WIN;
                else
                {
                    uint v;
                    if (!TryParseKey(u, out v)) return false;
                    vk = v;
                }
            }
            return vk != 0;
        }

        private static bool TryParseKey(string u, out uint vk)
        {
            vk = 0;
            if (u.Length == 1)
            {
                char c = u[0];
                if (c >= 'A' && c <= 'Z') { vk = (uint)(0x41 + (c - 'A')); return true; }
                if (c >= '0' && c <= '9') { vk = (uint)(0x30 + (c - '0')); return true; }
                switch (c)
                {
                    case '`': vk = 0xC0; return true;
                    case '-': vk = 0xBD; return true;
                    case '=': vk = 0xBB; return true;
                    case '[': vk = 0xDB; return true;
                    case ']': vk = 0xDD; return true;
                    case '\\': vk = 0xDC; return true;
                    case ';': vk = 0xBA; return true;
                    case '\'': vk = 0xDE; return true;
                    case ',': vk = 0xBC; return true;
                    case '.': vk = 0xBE; return true;
                    case '/': vk = 0xBF; return true;
                }
                return false;
            }
            if (u.Length >= 2 && u[0] == 'F')
            {
                int n;
                if (int.TryParse(u.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n >= 1 && n <= 24)
                {
                    vk = (uint)(0x70 + n - 1);
                    return true;
                }
            }
            switch (u)
            {
                case "SPACE": vk = 0x20; return true;
                case "TAB": vk = 0x09; return true;
                case "ENTER": vk = 0x0D; return true;
                case "ESC": case "ESCAPE": vk = 0x1B; return true;
                case "DELETE": vk = 0x2E; return true;
                case "INSERT": vk = 0x2D; return true;
                case "HOME": vk = 0x24; return true;
                case "END": vk = 0x23; return true;
                case "PAGEUP": vk = 0x21; return true;
                case "PAGEDOWN": vk = 0x22; return true;
                case "PAUSE": vk = 0x13; return true;
                case "PRINTSCREEN": vk = 0x2C; return true;
            }
            return false;
        }
    }
}
