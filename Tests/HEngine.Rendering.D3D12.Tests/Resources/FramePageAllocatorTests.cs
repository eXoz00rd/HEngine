using HEngine.Rendering.Direct3D12.Resources;

namespace HEngine.Rendering.D3D12.Tests.Resources;

public class FramePageAllocatorTests
{
    [Fact(DisplayName = "Allocations made in one frame never overlap")]
    public void Allocations_In_One_Frame_Do_Not_Overlap()
    {
        var allocator = new FramePageAllocator(frameCount: 3, pageSize: 1024);
        allocator.BeginFrame(0);

        var first = allocator.Allocate(100, 16);
        var second = allocator.Allocate(100, 16);

        Assert.Equal(first.PageIndex, second.PageIndex);
        Assert.Equal(0ul, first.Offset);
        Assert.Equal(112ul, second.Offset);
    }

    [Fact(DisplayName = "An allocation that does not fit the current page moves to a new one")]
    public void Allocation_Beyond_Page_Uses_New_Page()
    {
        var allocator = new FramePageAllocator(frameCount: 1, pageSize: 256);
        allocator.BeginFrame(0);

        allocator.Allocate(200, 16);
        var second = allocator.Allocate(100, 16);

        Assert.Equal(new PageAllocation(1, 0, 256), second);
    }

    [Fact(DisplayName = "An allocation may fill a page exactly")]
    public void Allocation_Can_Fill_Page_Exactly()
    {
        var allocator = new FramePageAllocator(frameCount: 1, pageSize: 256);
        allocator.BeginFrame(0);

        allocator.Allocate(128, 16);

        Assert.Equal(new PageAllocation(0, 128, 256), allocator.Allocate(128, 16));
    }

    [Fact(DisplayName = "An allocation larger than the page size gets a page of its own size")]
    public void Oversized_Allocation_Gets_Dedicated_Page()
    {
        var allocator = new FramePageAllocator(frameCount: 1, pageSize: 256);
        allocator.BeginFrame(0);

        Assert.Equal(new PageAllocation(0, 0, 4096), allocator.Allocate(4096, 16));
    }

    [Fact(DisplayName = "Starting a frame again reuses its pages instead of growing")]
    public void BeginFrame_Reuses_Existing_Pages()
    {
        var allocator = new FramePageAllocator(frameCount: 2, pageSize: 256);

        allocator.BeginFrame(0);
        var first = allocator.Allocate(200, 16);
        var second = allocator.Allocate(200, 16);

        allocator.BeginFrame(1);
        allocator.Allocate(200, 16);

        allocator.BeginFrame(0);
        Assert.Equal(first, allocator.Allocate(200, 16));
        Assert.Equal(second, allocator.Allocate(200, 16));
    }

    [Fact(DisplayName = "Each frame in flight tracks its own pages")]
    public void Frames_Track_Pages_Independently()
    {
        var allocator = new FramePageAllocator(frameCount: 2, pageSize: 256);

        allocator.BeginFrame(0);
        allocator.Allocate(4096, 16);

        allocator.BeginFrame(1);

        Assert.Equal(new PageAllocation(0, 0, 256), allocator.Allocate(64, 16));
    }

    [Fact(DisplayName = "Constants stay aligned to 256 bytes when mixed with geometry in one page")]
    public void Constants_Stay_Aligned_Between_Geometry()
    {
        var allocator = new FramePageAllocator(frameCount: 1, pageSize: 4096);
        allocator.BeginFrame(0);

        var constants = allocator.Allocate(512, 256);
        var geometry = allocator.Allocate(100, 16);
        var nextConstants = allocator.Allocate(256, 256);

        Assert.Equal(0ul, constants.Offset);
        Assert.Equal(512ul, geometry.Offset);
        Assert.Equal(768ul, nextConstants.Offset);
    }

    [Theory(DisplayName = "BeginFrame rejects an index outside the configured frame count")]
    [InlineData(-1)]
    [InlineData(3)]
    public void BeginFrame_Rejects_Invalid_Index(int frameIndex)
    {
        var allocator = new FramePageAllocator(frameCount: 3, pageSize: 256);

        Assert.Throws<ArgumentOutOfRangeException>(() => allocator.BeginFrame(frameIndex));
    }

    [Fact(DisplayName = "Allocate rejects an empty size and an alignment that is not a power of two")]
    public void Allocate_Rejects_Invalid_Arguments()
    {
        var allocator = new FramePageAllocator(frameCount: 1, pageSize: 256);

        Assert.Throws<ArgumentOutOfRangeException>(() => allocator.Allocate(0, 16));
        Assert.Throws<ArgumentException>(() => allocator.Allocate(16, 12));
    }
}
