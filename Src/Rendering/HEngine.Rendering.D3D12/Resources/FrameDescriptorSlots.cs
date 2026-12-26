namespace HEngine.Rendering.Direct3D12.Resources;

public sealed class FrameDescriptorSlots
{
    private const int SharedSlotCount = 1;

    private readonly int _frameCount;
    private readonly int _maxDraws;
    private readonly int _slotsPerDraw;
    private readonly int _slotsPerFrame;

    public FrameDescriptorSlots(int frameCount, int maxDraws, int slotsPerDraw)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameCount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxDraws);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slotsPerDraw);

        _frameCount = frameCount;
        _maxDraws = maxDraws;
        _slotsPerDraw = slotsPerDraw;
        _slotsPerFrame = SharedSlotCount + maxDraws * slotsPerDraw;
    }

    public int TotalCount => _frameCount * _slotsPerFrame;

    public int GetSharedSlot(int frameIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frameIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(frameIndex, _frameCount);

        return frameIndex * _slotsPerFrame;
    }

    public int GetDrawSlot(int frameIndex, int drawIndex)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(drawIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(drawIndex, _maxDraws);

        return GetSharedSlot(frameIndex) + SharedSlotCount + drawIndex * _slotsPerDraw;
    }
}
