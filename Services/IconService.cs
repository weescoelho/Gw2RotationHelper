using System;
using System.Collections.Generic;
using Blish_HUD;
using Blish_HUD.Content;
using Blish_HUD.Modules.Managers;
using Microsoft.Xna.Framework.Graphics;

namespace Gw2RotationHelper.Services
{
    public class IconService : IDisposable
    {
        private static readonly Logger Logger = Logger.GetLogger<IconService>();
        private readonly Dictionary<string, AsyncTexture2D> _cache = new Dictionary<string, AsyncTexture2D>(StringComparer.OrdinalIgnoreCase);
        private readonly object _sync = new object();
        private readonly ContentsManager _contents;
        private bool _disposed;

        public IconService(ContentsManager contents)
        {
            _contents = contents;
        }

        public AsyncTexture2D GetIcon(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            url = url.Trim();

            lock (_sync)
            {
                if (_disposed) return null;
                if (_cache.TryGetValue(url, out var cached)) return cached;

                try
                {
                    // Blish HUD renders/downloads remote textures and caches them internally as well.
                    // "ref:name.png" is a picture shipped with the module; anything else is a GW2 render URL.
                    AsyncTexture2D tex = url.StartsWith("ref:", StringComparison.OrdinalIgnoreCase)
                        ? _contents.GetTexture(url.Substring(4))
                        : GameService.Content.GetRenderServiceTexture(url);
                    _cache[url] = tex;
                    return tex;
                }
                catch (Exception ex)
                {
                    Logger.Debug(ex, $"Failed to load icon texture: {url}");
                    _cache[url] = null;
                    return null;
                }
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                _disposed = true;
                _cache.Clear();
            }
        }
    }
}
