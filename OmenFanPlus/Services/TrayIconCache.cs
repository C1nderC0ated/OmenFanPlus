using System.Runtime.InteropServices;

namespace OmenFanPlus.Services
{
    /// <summary>
    /// The tray icons drawn so far, by the number they show, so that an icon is drawn and turned into an icon
    /// handle once per number rather than once per tick. Drawing one and handing it to the shell took 0.6-1.1 ms
    /// of CPU time on the UI thread every 3 s; handing over an icon that already exists takes 0.1-0.2 ms. Asking
    /// for the number already shown returns the same <see cref="Icon"/>, so the caller can leave the shell alone.
    ///
    /// The cache owns the icon handles (Bitmap.GetHicon hands out a handle the caller must destroy). Icons set
    /// aside by a change of size, or by the cache filling up, are destroyed one call later, once the caller has
    /// had the chance to give the shell the new one. Used from the UI thread only.
    /// </summary>
    internal sealed class TrayIconCache : IDisposable
    {
        /// <summary>More numbers than a temperature goes through in practice; beyond it the cache starts over.</summary>
        internal const int Capacity = 128;

        private readonly Dictionary<string, Entry> _icons = new();
        private readonly List<Entry> _retired = new();
        private int _size;
        private bool _disposed;

        /// <summary>The icons that can be handed out again.</summary>
        internal int Count => _icons.Count;

        /// <summary>The icons set aside and not destroyed yet.</summary>
        internal int RetiredCount => _retired.Count;

        /// <summary>The icon showing this label at this pixel size; drawn now if it wasn't before.</summary>
        public Icon Get(string label, int size)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            DestroyRetired();

            if (size != _size || (_icons.Count >= Capacity && !_icons.ContainsKey(label)))
            {
                // Another display scaling, or more numbers than expected: none of the icons held is reused. The
                // shell may still be showing one of them, so they go only at the next call.
                _retired.AddRange(_icons.Values);
                _icons.Clear();
                _size = size;
            }

            if (!_icons.TryGetValue(label, out var entry))
            {
                entry = Entry.Create(label, size);
                _icons.Add(label, entry);
            }

            return entry.Icon;
        }

        /// <summary>Destroys every icon. Only for when the shell shows none of them any more.</summary>
        public void Clear()
        {
            DestroyRetired();
            foreach (var entry in _icons.Values)
                entry.Destroy();
            _icons.Clear();
            _size = 0;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            Clear();
            _disposed = true;
        }

        private void DestroyRetired()
        {
            foreach (var entry in _retired)
                entry.Destroy();
            _retired.Clear();
        }

        private readonly record struct Entry(Icon Icon, IntPtr Handle)
        {
            public static Entry Create(string label, int size)
            {
                using var bitmap = TrayIconRenderer.Render(label, size);
                var handle = bitmap.GetHicon();
                try
                {
                    // The Icon only refers to the handle; it is destroyed in Destroy.
                    return new Entry(Icon.FromHandle(handle), handle);
                }
                catch
                {
                    DestroyIcon(handle);
                    throw;
                }
            }

            public void Destroy()
            {
                Icon.Dispose();
                DestroyIcon(Handle);
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr handle);
    }
}
