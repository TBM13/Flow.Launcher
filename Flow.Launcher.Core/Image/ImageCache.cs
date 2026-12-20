using System.Diagnostics.CodeAnalysis;
using System.Windows.Media;
using BitFaster.Caching;
using BitFaster.Caching.Lfu;

namespace Flow.Launcher.Core.Image;

public class ImageCache<Key>(int smallCapacity, int fullCapacity, IEqualityComparer<Key>? keyComparer = null)
    where Key : notnull
{
    public ImageCache(int capacity, IEqualityComparer<Key>? keyComparer = null)
        : this(capacity, capacity, keyComparer)
    {
    }

    private readonly ICache<Key, ImageSource> _smallCache =
        new ConcurrentLfuBuilder<Key, ImageSource>()
            .WithKeyComparer(keyComparer ?? EqualityComparer<Key>.Default)
            .WithCapacity(smallCapacity)
            .Build();

    private readonly ICache<Key, ImageSource> _fullCache =
        new ConcurrentLfuBuilder<Key, ImageSource>()
            .WithKeyComparer(keyComparer ?? EqualityComparer<Key>.Default)
            .WithCapacity(fullCapacity)
            .Build();

    private ICache<Key, ImageSource> GetCache(bool isFullImage) => isFullImage ? _fullCache : _smallCache;

    public ImageSource? this[Key key, bool isFullImage = false]
    {
        get => GetCache(isFullImage).TryGet(key, out ImageSource? value) ? value : null;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            GetCache(isFullImage).AddOrUpdate(key, value);
        }
    }

    public bool TryGetValue(Key key, bool isFullImage, [NotNullWhen(true)] out ImageSource? image)
    {
        return GetCache(isFullImage).TryGet(key, out image);
    }
}
