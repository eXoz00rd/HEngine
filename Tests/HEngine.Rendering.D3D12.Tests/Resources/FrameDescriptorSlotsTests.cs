using HEngine.Rendering.Direct3D12.Resources;

namespace HEngine.Rendering.D3D12.Tests.Resources;

public class FrameDescriptorSlotsTests
{
    [Fact(DisplayName = "Frames in flight never share a descriptor slot and together fill the heap exactly")]
    public void Slots_Are_Unique_Across_Frames()
    {
        const int frameCount = 3;
        const int maxDraws = 4;
        const int slotsPerDraw = 5;
        var slots = new FrameDescriptorSlots(frameCount, maxDraws, slotsPerDraw);
        var used = new List<int>();

        for (var frame = 0; frame < frameCount; frame++)
        {
            used.Add(slots.GetSharedSlot(frame));
            for (var draw = 0; draw < maxDraws; draw++)
                used.AddRange(Enumerable.Range(slots.GetDrawSlot(frame, draw), slotsPerDraw));
        }

        Assert.Equal(Enumerable.Range(0, slots.TotalCount), used.Order());
    }

    [Theory(DisplayName = "A frame or draw outside the configured range is rejected")]
    [InlineData(-1, 0)]
    [InlineData(3, 0)]
    [InlineData(0, -1)]
    [InlineData(0, 4)]
    public void Out_Of_Range_Index_Is_Rejected(int frameIndex, int drawIndex)
    {
        var slots = new FrameDescriptorSlots(frameCount: 3, maxDraws: 4, slotsPerDraw: 5);

        Assert.Throws<ArgumentOutOfRangeException>(() => slots.GetDrawSlot(frameIndex, drawIndex));
    }
}
