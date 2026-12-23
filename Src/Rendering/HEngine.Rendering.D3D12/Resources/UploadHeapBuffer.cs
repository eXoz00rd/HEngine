using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;
using Silk.NET.DXGI;
using Range = Silk.NET.Direct3D12.Range;

namespace HEngine.Rendering.Direct3D12.Resources;

internal static class UploadHeapBuffer
{
    public static unsafe ComPtr<ID3D12Resource> CreateMapped(ComPtr<ID3D12Device> device, ulong size, out nint cpuAddress)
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

        var result = device.CreateCommittedResource(
            in heapProps,
            HeapFlags.None,
            in resourceDesc,
            ResourceStates.GenericRead,
            null,
            out ComPtr<ID3D12Resource> resource);

        if (result < 0)
            throw new InvalidOperationException($"Failed to create upload buffer. HRESULT: {result:X8}");

        void* mapped;
        result = resource.Map(0u, (Range*)null, &mapped);
        if (result < 0)
        {
            resource.Dispose();
            throw new InvalidOperationException($"Failed to map upload buffer. HRESULT: {result:X8}");
        }

        cpuAddress = (nint)mapped;
        return resource;
    }
}
