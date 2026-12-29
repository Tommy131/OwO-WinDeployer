namespace OwOWinDeployer.App.Services.Link.Files;

// Keep disjoint intervals per file. A zero-byte file still needs a successful read.
internal sealed class ClipboardCoverage(ClipboardFile[] entries)
{
    private readonly Dictionary<int, List<(long Start, long End)>> _ranges = [];
    private int _remaining = entries.Count(entry => !entry.Directory);
    private int _intervals;
    internal long Bytes { get; private set; }
    internal bool Complete => _remaining == 0;

    internal void Add(int index, long start, int length)
    {
        var size = entries[index].Size;
        if (!_ranges.TryGetValue(index, out var ranges)) _ranges.Add(index, ranges = []);
        if (ranges.Count == 1 && ranges[0] == (0L, size)) return;
        var end = start + length;
        var low = 0;
        var high = ranges.Count;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (ranges[middle].End < start) low = middle + 1;
            else high = middle;
        }
        var last = low;
        long covered = 0;
        while (last < ranges.Count && ranges[last].Start <= end)
        {
            var range = ranges[last++];
            start = Math.Min(start, range.Start);
            end = Math.Max(end, range.End);
            covered += range.End - range.Start;
        }
        var removed = last - low;
        // Bound memory even when a peer requests many isolated bytes.
        if (removed == 0 && _intervals >= FilePaths.EntryLimit * 2)
            throw new FileTransferException(FileResult.Limit);
        ranges.RemoveRange(low, removed);
        ranges.Insert(low, (start, end));
        _intervals += 1 - removed;
        Bytes += end - start - covered;
        if (start == 0 && end == size) _remaining--;
    }
}
