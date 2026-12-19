using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace SuperClip.Sync
{
    // Tiny HTTP/1.1 server (one request per connection) for the phone web page.
    // Routes: GET /  GET /api/items  POST /api/send  (all need ?t=<token> or X-Token)
    internal sealed class HttpServer
    {
        private readonly List<TcpListener> _listeners = new List<TcpListener>();
        private volatile bool _running;
        private readonly string _token;
        private readonly ItemStore _store;
        private readonly Func<string, bool> _setClipboard;
        private readonly Action<string> _onSent;
        private readonly int _ttlMs;

        public int Port { get; private set; }
        public List<string> Urls { get; private set; }

        public HttpServer(IList<IPAddress> binds, int port, string token, ItemStore store, Func<string, bool> setClipboard, Action<string> onSent, int ttlMs)
        {
            _token = token;
            _store = store;
            _setClipboard = setClipboard;
            _onSent = onSent;
            _ttlMs = ttlMs;
            Urls = new List<string>();

            int usePort = port;
            foreach (IPAddress ip in binds)
            {
                TcpListener l = new TcpListener(ip, usePort);
                try { l.Start(); }
                catch (SocketException) { continue; }
                if (Port == 0)
                {
                    Port = ((IPEndPoint)l.LocalEndpoint).Port;
                    if (usePort == 0) usePort = Port;
                }
                _listeners.Add(l);
                string host = ip.AddressFamily == AddressFamily.InterNetworkV6 ? "[" + ip + "]" : ip.ToString();
                Urls.Add("http://" + host + ":" + Port + "/?t=" + _token);
            }
            if (_listeners.Count == 0) throw new InvalidOperationException("无法监听端口 " + port);
        }

        public void Start()
        {
            _running = true;
            foreach (TcpListener l in _listeners)
            {
                TcpListener listener = l;
                Thread t = new Thread(delegate() { AcceptLoop(listener); });
                t.IsBackground = true;
                t.Start();
            }
        }

        public void Stop()
        {
            _running = false;
            foreach (TcpListener l in _listeners)
            {
                try { l.Stop(); } catch { }
            }
            _listeners.Clear();
        }

        private void AcceptLoop(TcpListener l)
        {
            while (_running)
            {
                TcpClient c = null;
                try { c = l.AcceptTcpClient(); }
                catch { if (!_running) return; continue; }
                ThreadPool.QueueUserWorkItem(delegate(object o) { HandleClient((TcpClient)o); }, c);
            }
        }

        private void HandleClient(TcpClient c)
        {
            try
            {
                c.ReceiveTimeout = 5000;
                c.SendTimeout = 5000;
                using (c)
                using (NetworkStream s = c.GetStream())
                {
                    byte[] buf = new byte[16384];
                    int len = 0;
                    int headerEnd = -1;
                    while (len < buf.Length)
                    {
                        int n = s.Read(buf, len, buf.Length - len);
                        if (n <= 0) break;
                        len += n;
                        headerEnd = FindHeaderEnd(buf, len);
                        if (headerEnd >= 0) break;
                    }
                    if (headerEnd < 0) return;

                    string head = Encoding.ASCII.GetString(buf, 0, headerEnd);
                    string[] lines = head.Split(new string[] { "\r\n" }, StringSplitOptions.None);
                    if (lines.Length == 0) return;
                    string[] first = lines[0].Split(' ');
                    if (first.Length < 2) { Send(s, 400, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("bad request")); return; }
                    string method = first[0].ToUpperInvariant();
                    string target = first[1];

                    int contentLength = 0;
                    string hdrToken = null;
                    bool expectContinue = false;
                    for (int i = 1; i < lines.Length; i++)
                    {
                        int cidx = lines[i].IndexOf(':');
                        if (cidx <= 0) continue;
                        string k = lines[i].Substring(0, cidx).Trim();
                        string v = lines[i].Substring(cidx + 1).Trim();
                        if (k.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) int.TryParse(v, out contentLength);
                        else if (k.Equals("X-Token", StringComparison.OrdinalIgnoreCase)) hdrToken = v;
                        else if (k.Equals("Expect", StringComparison.OrdinalIgnoreCase)) expectContinue = v.IndexOf("100-continue", StringComparison.OrdinalIgnoreCase) >= 0;
                    }

                    if (contentLength < 0 || contentLength > 1024 * 1024)
                    {
                        Send(s, 413, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("too large"));
                        return;
                    }
                    if (expectContinue)
                    {
                        byte[] cont = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");
                        s.Write(cont, 0, cont.Length);
                        s.Flush();
                    }
                    byte[] body = new byte[contentLength];
                    int already = len - (headerEnd + 4);
                    int got = 0;
                    if (already > 0)
                    {
                        got = Math.Min(already, contentLength);
                        Array.Copy(buf, headerEnd + 4, body, 0, got);
                    }
                    while (got < contentLength)
                    {
                        int n = s.Read(body, got, contentLength - got);
                        if (n <= 0) break;
                        got += n;
                    }

                    string path, query;
                    SplitTarget(target, out path, out query);
                    string token = GetQuery(query, "t");
                    if (token == null) token = hdrToken;
                    bool authorized = _token != null && token != null && FixedEquals(token, _token);

                    if (path == "/" || path == "/index.html")
                    {
                        if (!authorized) { Send(s, 401, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("401 需要配对链接（扫描电脑上的二维码）")); return; }
                        Send(s, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(WebPage.Build(_token, _ttlMs)));
                        return;
                    }
                    if (path == "/favicon.ico") { Send(s, 204, "text/plain", new byte[0]); return; }
                    if (!authorized) { Send(s, 401, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("unauthorized")); return; }

                    if (path == "/api/items" && method == "GET")
                    {
                        SendJson(s, 200, ItemsJson());
                        return;
                    }
                    if (path == "/api/send" && method == "POST")
                    {
                        string text = Encoding.UTF8.GetString(body, 0, got);
                        if (text.Length == 0 || text.Trim().Length == 0)
                        {
                            SendJson(s, 400, "{\"ok\":false,\"err\":\"empty\"}");
                            return;
                        }
                        bool ok = _setClipboard(text);
                        if (ok)
                        {
                            _store.Add(text);
                            Action<string> cb = _onSent;
                            if (cb != null) { try { cb(text); } catch { } }
                        }
                        SendJson(s, ok ? 200 : 500, ok ? "{\"ok\":true}" : "{\"ok\":false,\"err\":\"clipboard busy\"}");
                        return;
                    }
                    Send(s, 404, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("not found"));
                }
            }
            catch { }
        }

        private string ItemsJson()
        {
            List<ItemStore.Entry> items = _store.Snapshot();
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"ttlMs\":").Append(_ttlMs).Append(",\"items\":[");
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("{\"id\":").Append(items[i].Id)
                  .Append(",\"remainMs\":").Append(_store.RemainMs(items[i]))
                  .Append(",\"text\":\"");
                AppendJsonString(sb, items[i].Text);
                sb.Append("\"}");
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static void AppendJsonString(StringBuilder sb, string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20 || ch == '\u2028' || ch == '\u2029') sb.Append("\\u").Append(((int)ch).ToString("x4"));
                        else sb.Append(ch);
                        break;
                }
            }
        }

        private static int FindHeaderEnd(byte[] buf, int len)
        {
            for (int i = 0; i + 3 < len; i++)
            {
                if (buf[i] == 13 && buf[i + 1] == 10 && buf[i + 2] == 13 && buf[i + 3] == 10) return i;
            }
            return -1;
        }

        private static void SplitTarget(string target, out string path, out string query)
        {
            path = target;
            query = "";
            int q = target.IndexOf('?');
            if (q >= 0)
            {
                path = target.Substring(0, q);
                query = target.Substring(q + 1);
            }
            int hash = path.IndexOf('#');
            if (hash >= 0) path = path.Substring(0, hash);
        }

        private static string GetQuery(string query, string key)
        {
            if (string.IsNullOrEmpty(query)) return null;
            string[] parts = query.Split('&');
            for (int i = 0; i < parts.Length; i++)
            {
                int eq = parts[i].IndexOf('=');
                string k = eq >= 0 ? parts[i].Substring(0, eq) : parts[i];
                if (k == key) return eq >= 0 ? UrlDecode(parts[i].Substring(eq + 1)) : "";
            }
            return null;
        }

        private static string UrlDecode(string s)
        {
            try { return Uri.UnescapeDataString(s.Replace("+", " ")); }
            catch { return s; }
        }

        private static bool FixedEquals(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        private static void SendJson(NetworkStream s, int code, string json)
        {
            Send(s, code, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));
        }

        private static void Send(NetworkStream s, int code, string contentType, byte[] body)
        {
            string reason = code == 200 ? "OK" : code == 204 ? "No Content" : code == 400 ? "Bad Request"
                : code == 401 ? "Unauthorized" : code == 404 ? "Not Found" : code == 413 ? "Payload Too Large"
                : code == 500 ? "Internal Server Error" : "Status";
            StringBuilder h = new StringBuilder();
            h.Append("HTTP/1.1 ").Append(code).Append(' ').Append(reason).Append("\r\n");
            h.Append("Content-Type: ").Append(contentType).Append("\r\n");
            h.Append("Content-Length: ").Append(body.Length).Append("\r\n");
            h.Append("Cache-Control: no-store\r\n");
            h.Append("X-Content-Type-Options: nosniff\r\n");
            h.Append("Connection: close\r\n\r\n");
            byte[] head = Encoding.ASCII.GetBytes(h.ToString());
            s.Write(head, 0, head.Length);
            if (body.Length > 0) s.Write(body, 0, body.Length);
            s.Flush();
        }
    }
}
