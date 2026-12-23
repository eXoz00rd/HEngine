namespace HEngine.Rendering.Direct3D12.Resources;

public sealed class FramePageAllocator
{
    private readonly FramePages[] _frames;
    private readonly ulong _pageSize;
    private FramePages _current;

    public FramePageAllocator(int frameCount, ulong pageSize)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameCount);
        ArgumentOutOfRangeException.ThrowIfZero(pageSize);

        _pageSize = pageSize;
        _frames = new FramePages[frameCount];
        for (var i = 0; i < frameCount; i++)
            _frames[i] = new FramePages();

        _current = _frames[0];
    }

    public void BeginFrame(int frameIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(frameIndex, _frames.Length);

        _current = _frames[frameIndex];
        _current.PageIndex = 0;
        _current.Offset = 0;
    }

    public PageAllocation Allocate(ulong size, ulong alignment)
    {
        ArgumentOutOfRangeException.ThrowIfZero(size);
        if (!ulong.IsPow2(alignment))
            throw new ArgumentException("Alignment must be a power of two.", nameof(alignment));

        while (_current.PageIndex < _current.PageSizes.Count)
        {
            var pageSize = _current.PageSizes[_current.PageIndex];
            var offset = (_current.Offset + alignment - 1) & ~(alignment - 1);

            if (offset <= pageSize && size <= pageSize - offset)
            {
                _current.Offset = offset + size;
                return new PageAllocation(_current.PageIndex, offset, pageSize);
            }

            _current.PageIndex++;
            _current.Offset = 0;
        }

        var newPageSize = Math.Max(_pageSize, size);
        _current.PageSizes.Add(newPageSize);
        _current.Offset = size;
        return new PageAllocation(_current.PageIndex, 0, newPageSize);
    }

    private sealed class FramePages
    {
        public List<ulong> PageSizes { get; } = [];
        public int PageIndex { get; set; }
        public ulong Offset { get; set; }
    }
}

public readonly record struct PageAllocation(int PageIndex, ulong Offset, ulong PageSize);
