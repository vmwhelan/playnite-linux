using Avalonia.Media.Imaging;
using Playnite.SDK;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Playnite.UI.Services
{
    /// <summary>
    /// Decodes images off the UI thread at the size they're shown, with a small
    /// LRU cache so scrolling back through a library doesn't decode again.
    /// </summary>
    public static class ImageLoader
    {
        private static readonly ILogger logger = LogManager.GetLogger();
        private const int capacity = 600;
        private static readonly object cacheLock = new object();
        private static readonly Dictionary<string, LinkedListNode<(string key, Bitmap bitmap)>> cache = new();
        private static readonly LinkedList<(string key, Bitmap bitmap)> lru = new();
        private static readonly SemaphoreSlim decodeSlots = new SemaphoreSlim(Math.Max(2, Environment.ProcessorCount / 2));

        public static async Task<Bitmap> LoadAsync(string path, int decodeWidth)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return null;
            }

            var key = $"{decodeWidth}|{path}";
            lock (cacheLock)
            {
                if (cache.TryGetValue(key, out var node))
                {
                    lru.Remove(node);
                    lru.AddFirst(node);
                    return node.Value.bitmap;
                }
            }

            await decodeSlots.WaitAsync().ConfigureAwait(false);
            try
            {
                var bitmap = await Task.Run(() =>
                {
                    using var stream = File.OpenRead(path);
                    return decodeWidth > 0
                        ? Bitmap.DecodeToWidth(stream, decodeWidth, BitmapInterpolationMode.HighQuality)
                        : new Bitmap(stream);
                }).ConfigureAwait(false);

                lock (cacheLock)
                {
                    if (!cache.ContainsKey(key))
                    {
                        cache[key] = lru.AddFirst((key, bitmap));
                        while (lru.Count > capacity)
                        {
                            var last = lru.Last;
                            lru.RemoveLast();
                            cache.Remove(last.Value.key);
                        }
                    }
                }

                return bitmap;
            }
            catch (Exception e)
            {
                logger.Warn(e, $"Failed to load image {path}");
                return null;
            }
            finally
            {
                decodeSlots.Release();
            }
        }
    }
}
