using System.Runtime.InteropServices;
using HEngine.Rendering.DirectX12;
using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;
using Silk.NET.DXGI;
using Range = Silk.NET.Direct3D12.Range;

namespace HEngine.Rendering.Direct3D12.Resources;

public sealed class FrameUploadBuffer : IDisposable
{
    private const ulong PageSize = 1024 * 1024;
    private const ulong Alignment = 16;

    private readonly ComPtr<ID3D12Device> _device;
    private readonly DirectX12CommandQueue _commandQueue;
    private readonly FramePageAllocator _allocator = new(DirectX12CommandQueue.FrameCount, PageSize);
    private readonly List<UploadPage>[] _pages = new List<UploadPage>[DirectX12CommandQueue.FrameCount];
    private ulong _frameNumber;
    private bool _disposed;

    public FrameUploadBuffer(ComPtr<ID3D12Device> device, DirectX12CommandQueue commandQueue)
    {
        _device = device;
        _commandQueue = commandQueue ?? throw new ArgumentNullException(nameof(commandQueue));

        for (var i = 0; i < _pages.Length; i++)
            _pages[i] = [];
    }

    public unsafe ulong Upload<T>(ReadOnlySpan<T> data) where T : unmanaged
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_frameNumber != _commandQueue.FrameNumber)
        {
            _allocator.BeginFrame(_commandQueue.CurrentFrameIndex);
            _frameNumber = _commandQueue.FrameNumber;
        }

        var bytes = MemoryMarshal.AsBytes(data);
        var allocation = _allocator.Allocate((ulong)bytes.Length, Alignment);
        var framePages = _pages[_commandQueue.CurrentFrameIndex];

        if (allocation.PageIndex == framePages.Count)
            framePages.Add(CreatePage(allocation.PageSize));

        var page = framePages[allocation.PageIndex];
        bytes.CopyTo(new Span<byte>((byte*)page.CpuAddress + allocation.Offset, bytes.Length));

        return page.GpuAddress + allocation.Offset;
    }

    public unsafe void Dispose()
    {
        if (_disposed)
            return;

        foreach (var framePages in _pages)
        {
            foreach (var page in framePages)
            {
                page.Resource.Unmap(0u, (Range*)null);
                page.Resource.Dispose();
            }

            framePages.Clear();
        }

        _disposed = true;
    }

    private unsafe UploadPage CreatePage(ulong size)
    {
        var heapProps = new HeapProperties
        {
            Type = HeapType.Upload,
            CPUPageProperty = CpuPageProperty.Unknown,
            MemoryPoolPreference = MemoryPool.Unknown
        };

        var resourceDesc = new ResourceDesc
        {
            Dimension = ResourceDimension.Buffer,
            Alignment = 0,
            Width = size,
            Height = 1,
            DepthOrArraySize = 1,
            MipLevels = 1,
            Format = Format.FormatUnknown,
            SampleDesc = new SampleDesc { Count = 1, Quality = 0 },
            Layout = TextureLayout.LayoutRowMajor,
            Flags = ResourceFlags.None
        };

        var result = _device.CreateCommittedResource(
            in heapProps,
            HeapFlags.None,
            in resourceDesc,
            ResourceStates.GenericRead,
            null,
            out ComPtr<ID3D12Resource> resource);

        if (result < 0)
            throw new InvalidOperationException($"Failed to create frame upload page. HRESULT: {result:X8}");

        void* cpuAddress;
        result = resource.Map(0u, (Range*)null, &cpuAddress);
        if (result < 0)
        {
            resource.Dispose();
            throw new InvalidOperationException($"Failed to map frame upload page. HRESULT: {result:X8}");
        }

        return new UploadPage(resource, (nint)cpuAddress, resource.GetGPUVirtualAddress());
    }

    private readonly record struct UploadPage(ComPtr<ID3D12Resource> Resource, nint CpuAddress, ulong GpuAddress);
}
