using Flow.Launcher.PluginSDK.API;

namespace Flow.Launcher.Plugin.ClipboardHistory.Core;

/// <summary>
/// Thread-safe in-memory store of clipboard history entries ordered with pinned entries first,
/// and latest-to-oldest within each group.
/// </summary>
public sealed class ClipboardHistoryStore
{
    private readonly Lock _lock = new();
    private readonly List<ClipboardEntry> _entries = [];
    private int _maxUnpinnedItems;

    public event Action? HistoryChanged;

    public ClipboardHistoryStore(int maxItems = Settings.DefaultMaxHistoryCount)
    {
        _maxUnpinnedItems = Math.Clamp(maxItems, Settings.MinHistoryCount, Settings.MaxHistoryCountLimit);
    }

    public int Count
    {
        get
        {
            lock (_lock)
                return _entries.Count;
        }
    }

    public int PinnedCount
    {
        get
        {
            lock (_lock)
                return _entries.Count(static e => e.IsPinned);
        }
    }

    public void SetMaxItems(int maxItems)
    {
        int clamped = Math.Clamp(maxItems, Settings.MinHistoryCount, Settings.MaxHistoryCountLimit);
        bool changed = false;

        lock (_lock)
        {
            _maxUnpinnedItems = clamped;
            changed = TrimUnpinnedNoLock();
        }

        if (changed)
            HistoryChanged?.Invoke();
    }

    /// <summary>
    /// Adds a newly captured entry or promotes an existing duplicate entry to the top of its section.
    /// </summary>
    public ClipboardEntry AddOrPromote(ClipboardEntry candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        ClipboardEntry result;
        lock (_lock)
        {
            int existingIndex = FindByContentKeyNoLock(candidate.ContentKey);
            if (existingIndex >= 0)
            {
                ClipboardEntry existing = _entries[existingIndex];
                existing.CopiedAt = candidate.CopiedAt;
                _entries.RemoveAt(existingIndex);
                InsertSortedNoLock(existing);
                result = existing;
            }
            else
            {
                InsertSortedNoLock(candidate);
                TrimUnpinnedNoLock();
                result = candidate;
            }
        }

        HistoryChanged?.Invoke();
        return result;
    }

    /// <summary>
    /// Updates an entry's timestamp and moves it to the top of its section (pinned or unpinned).
    /// </summary>
    public bool PromoteToTop(Guid id, DateTimeOffset? now = null)
    {
        lock (_lock)
        {
            int idx = FindByIdNoLock(id);
            if (idx < 0)
                return false;

            ClipboardEntry entry = _entries[idx];
            entry.CopiedAt = now ?? DateTimeOffset.Now;
            _entries.RemoveAt(idx);
            InsertSortedNoLock(entry);
        }

        HistoryChanged?.Invoke();
        return true;
    }

    public bool TogglePin(Guid id)
    {
        bool isPinned;
        lock (_lock)
        {
            int idx = FindByIdNoLock(id);
            if (idx < 0)
                return false;

            ClipboardEntry entry = _entries[idx];
            entry.IsPinned = !entry.IsPinned;
            isPinned = entry.IsPinned;
            _entries.RemoveAt(idx);
            InsertSortedNoLock(entry);
            if (!isPinned)
                TrimUnpinnedNoLock();
        }

        HistoryChanged?.Invoke();
        return true;
    }

    public bool Remove(Guid id)
    {
        lock (_lock)
        {
            int idx = FindByIdNoLock(id);
            if (idx < 0)
                return false;

            _entries.RemoveAt(idx);
        }

        HistoryChanged?.Invoke();
        return true;
    }

    public int Clear(bool includePinned = true)
    {
        int removed;
        lock (_lock)
        {
            if (includePinned)
            {
                removed = _entries.Count;
                _entries.Clear();
            }
            else
            {
                removed = _entries.RemoveAll(static e => !e.IsPinned);
            }
        }

        if (removed > 0)
            HistoryChanged?.Invoke();

        return removed;
    }

    public ClipboardEntry? FindById(Guid id)
    {
        lock (_lock)
        {
            int idx = FindByIdNoLock(id);
            return idx >= 0 ? _entries[idx] : null;
        }
    }

    /// <summary>
    /// Returns a snapshot ordered pinned-first, latest-to-oldest.
    /// </summary>
    public IReadOnlyList<ClipboardEntry> GetSnapshot()
    {
        lock (_lock)
            return [.. _entries];
    }

    /// <summary>
    /// Searches entries, preserving latest-to-oldest order on empty queries and sorting by match score + recency when filtering.
    /// </summary>
    public IReadOnlyList<(ClipboardEntry Entry, int Score)> Search(string query, IStringMatcher? matcher)
    {
        IReadOnlyList<ClipboardEntry> snapshot = GetSnapshot();
        if (snapshot.Count == 0)
            return [];

        if (string.IsNullOrWhiteSpace(query))
        {
            List<(ClipboardEntry Entry, int Score)> all = new(snapshot.Count);
            int baseScore = Math.Max(10_000, snapshot.Count + 100);
            for (int i = 0; i < snapshot.Count; i++)
                all.Add((snapshot[i], baseScore - i));

            return all;
        }

        List<(ClipboardEntry Entry, int MatchScore, int Index)> matched = [];
        for (int i = 0; i < snapshot.Count; i++)
        {
            ClipboardEntry entry = snapshot[i];
            int score = entry.MatchScore(query, matcher);
            if (score > 0)
                matched.Add((entry, score, i));
        }

        matched.Sort(static (a, b) =>
        {
            int pinCmp = b.Entry.IsPinned.CompareTo(a.Entry.IsPinned);
            if (pinCmp != 0)
                return pinCmp;

            int scoreCmp = b.MatchScore.CompareTo(a.MatchScore);
            if (scoreCmp != 0)
                return scoreCmp;

            return a.Index.CompareTo(b.Index);
        });

        List<(ClipboardEntry Entry, int Score)> results = new(matched.Count);
        int topScore = Math.Max(10_000, matched.Count + 100);
        for (int i = 0; i < matched.Count; i++)
            results.Add((matched[i].Entry, topScore - i));

        return results;
    }

    private int FindByIdNoLock(Guid id)
    {
        for (int i = 0; i < _entries.Count; i++)
        {
            if (_entries[i].Id == id)
                return i;
        }

        return -1;
    }

    private int FindByContentKeyNoLock(string contentKey)
    {
        for (int i = 0; i < _entries.Count; i++)
        {
            if (string.Equals(_entries[i].ContentKey, contentKey, StringComparison.Ordinal))
                return i;
        }

        return -1;
    }

    private void InsertSortedNoLock(ClipboardEntry entry)
    {
        // Keep pinned entries at top (newest first), followed by unpinned entries (newest first).
        int insertIndex = 0;
        while (insertIndex < _entries.Count)
        {
            ClipboardEntry current = _entries[insertIndex];

            if (entry.IsPinned && !current.IsPinned)
                break;

            if (entry.IsPinned == current.IsPinned && entry.CopiedAt >= current.CopiedAt)
                break;

            insertIndex++;
        }

        _entries.Insert(insertIndex, entry);
    }

    private bool TrimUnpinnedNoLock()
    {
        int unpinnedCount = 0;
        for (int i = 0; i < _entries.Count; i++)
        {
            if (!_entries[i].IsPinned)
                unpinnedCount++;
        }

        if (unpinnedCount <= _maxUnpinnedItems)
            return false;

        int toRemove = unpinnedCount - _maxUnpinnedItems;
        for (int i = _entries.Count - 1; i >= 0 && toRemove > 0; i--)
        {
            if (!_entries[i].IsPinned)
            {
                _entries.RemoveAt(i);
                toRemove--;
            }
        }

        return true;
    }
}
