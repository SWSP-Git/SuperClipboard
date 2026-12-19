using System;
using System.Collections.Generic;

namespace SuperClip.Sync
{
    // In-memory, self-expiring list of the latest clipboard texts shown to the phone.
    // Nothing is written to disk: close the app and the content is gone.
    internal sealed class ItemStore
    {
        public sealed class Entry
        {
            public long Id;
            public string Text;
            public long TimeMs;
        }

        private const int MaxItems = 20;
        private const int MaxTextChars = 50000;

        private readonly object _lock = new object();
        private readonly List<Entry> _items = new List<Entry>();   // oldest first
        private long _nextId = 1;
        private readonly int _ttlMs;

        public ItemStore(int ttlMs) { _ttlMs = ttlMs; }
        public int TtlMs { get { return _ttlMs; } }

        private static long NowMs()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalMilliseconds;
        }

        private void PruneLocked(long now)
        {
            for (int i = _items.Count - 1; i >= 0; i--)
            {
                if (now - _items[i].TimeMs > _ttlMs) _items.RemoveAt(i);
            }
        }

        public void Add(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (text.Length > MaxTextChars) text = text.Substring(0, MaxTextChars);
            long now = NowMs();
            lock (_lock)
            {
                PruneLocked(now);
                for (int i = _items.Count - 1; i >= 0; i--)
                {
                    if (_items[i].Text == text)
                    {
                        _items[i].TimeMs = now;
                        return;
                    }
                }
                Entry e = new Entry();
                e.Id = _nextId++;
                e.Text = text;
                e.TimeMs = now;
                _items.Add(e);
                while (_items.Count > MaxItems) _items.RemoveAt(0);
            }
        }

        // Newest first, expired entries removed.
        public List<Entry> Snapshot()
        {
            long now = NowMs();
            List<Entry> res = new List<Entry>();
            lock (_lock)
            {
                PruneLocked(now);
                for (int i = _items.Count - 1; i >= 0; i--) res.Add(_items[i]);
            }
            return res;
        }

        public int RemainMs(Entry e)
        {
            long now = NowMs();
            long r = e.TimeMs + _ttlMs - now;
            return r < 0 ? 0 : (int)r;
        }
    }
}
