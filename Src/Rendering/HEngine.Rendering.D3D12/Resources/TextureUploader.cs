using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;
using Silk.NET.DXGI;

namespace HEngine.Rendering.Direct3D12.Resources;

internal sealed class TextureUploader : IDisposable
{
    private readonly object _lock = new();
    private readonly ComPtr<ID3D12Device> _device;
    private readonly ComPtr<ID3D12CommandQueue> _queue;
    private ComPtr<ID3D12CommandAllocator> _allocator;
    private ComPtr<ID3D12GraphicsCommandList> _commandList;
    private ComPtr<ID3D12Fence> _fence;
    private ulong _fenceValue;
    private bool _disposed;

    public TextureUploader(ComPtr<ID3D12Device> device, ComPtr<ID3D12CommandQueue> queue)
    {
        _device = device;
        _queue = queue;

        ThrowIfFailed(device.CreateCommandAllocator(CommandListType.Direct, out _allocator), "create texture upload allocator");
        ThrowIfFailed(device.CreateCommandList(0, CommandListType.Direct, _allocator, new ComPtr<ID3D12PipelineState>(), out _commandList),
            "create texture upload command list");
        ThrowIfFailed(_commandList.Close(), "close texture upload command list");
        ThrowIfFailed(device.CreateFence(0, FenceFlags.None, out _fence), "create texture upload fence");
    }

    public unsafe void Upload(ComPtr<ID3D12Resource> texture, Format format, TextureUploadLayout layout, ReadOnlySpan<byte> pixels)
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var buffer = UploadHeapBuffer.CreateMapped(_device, layout.TotalSize, out var cpuAddress);
            try
            {
                layout.CopyTo(pixels, new Span<byte>((void*)cpuAddress, checked((int)layout.TotalSize)));

                ThrowIfFailed(_allocator.Reset(), "reset texture upload allocator");
                ThrowIfFailed(_commandList.Reset(_allocator, (ID3D12PipelineState*)null), "reset texture upload command list");
                RecordCopies(texture, buffer, format, layout);
                ThrowIfFailed(_commandList.Close(), "close texture upload command list");

                var commandList = (ID3D12CommandList*)_commandList.Handle;
                _queue.ExecuteCommandLists(1, &commandList);

                ThrowIfFailed(_queue.Signal(_fence, ++_fenceValue), "signal texture upload fence");
                ThrowIfFailed(_fence.SetEventOnCompletion(_fenceValue, (void*)null), "wait for texture upload");
            }
            finally
            {
                buffer.Dispose();
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
                return;

            _fence.Dispose();
            _commandList.Dispose();
            _allocator.Dispose();
            _disposed = true;
        }
    }

    private unsafe void RecordCopies(ComPtr<ID3D12Resource> texture, ComPtr<ID3D12Resource> buffer, Format format, TextureUploadLayout layout)
    {
        for (var i = 0; i < layout.Mips.Count; i++)
        {
            var mip = layout.Mips[i];

            var source = new TextureCopyLocation
            {
                PResource = buffer,
                Type = TextureCopyType.PlacedFootprint,
                PlacedFootprint = new PlacedSubresourceFootprint
                {
                    Offset = mip.UploadOffset,
                    Footprint = new SubresourceFootprint
                    {
                        Format = format,
                        Width = (uint)mip.Width,
                        Height = (uint)mip.Height,
                        Depth = 1,
                        RowPitch = (uint)mip.UploadRowPitch
                    }
                }
            };

            var destination = new TextureCopyLocation
            {
                PResource = texture,
                Type = TextureCopyType.SubresourceIndex,
                SubresourceIndex = (uint)i
            };

            _commandList.CopyTextureRegion(&destination, 0, 0, 0, &source, (Box*)null);
        }

        var barrier = new ResourceBarrier
        {
            Type = ResourceBarrierType.Transition,
            Flags = ResourceBarrierFlags.None,
            Transition = new ResourceTransitionBarrier
            {
                PResource = texture,
                StateBefore = ResourceStates.CopyDest,
                StateAfter = ResourceStates.PixelShaderResource,
                Subresource = D3D12.ResourceBarrierAllSubresources
            }
        };

        _commandList.ResourceBarrier(1, ref barrier);
    }

    private static void ThrowIfFailed(int result, string operation)
    {
        if (result < 0)
            throw new InvalidOperationException($"Failed to {operation}. HRESULT: {result:X8}");
    }
}
