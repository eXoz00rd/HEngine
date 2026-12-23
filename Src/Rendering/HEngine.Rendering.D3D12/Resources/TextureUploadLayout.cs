using HEngine.Rendering.Assets;

namespace HEngine.Rendering.Direct3D12.Resources;

public sealed class TextureUploadLayout
{
    private const int RowPitchAlignment = 256;
    private const ulong PlacementAlignment = 512;

    private TextureUploadLayout(TextureMipUpload[] mips, ulong totalSize)
    {
        Mips = mips;
        TotalSize = totalSize;
    }

    public IReadOnlyList<TextureMipUpload> Mips { get; }
    public ulong TotalSize { get; }

    public static TextureUploadLayout? TryCreate(TextureFormat format, int width, int height, int mipLevels, int sourceLength)
    {
        var (blockDimension, blockBytes) = GetBlock(format);
        if (blockBytes == 0)
            return null;

        var mips = new TextureMipUpload[mipLevels];
        var sourceOffset = 0;
        var uploadEnd = 0ul;

        for (var i = 0; i < mipLevels; i++)
        {
            var blocksWide = (Math.Max(1, width >> i) + blockDimension - 1) / blockDimension;
            var blocksHigh = (Math.Max(1, height >> i) + blockDimension - 1) / blockDimension;
            var rowBytes = blocksWide * blockBytes;
            var mipBytes = (long)rowBytes * blocksHigh;

            if (mipBytes > sourceLength - sourceOffset)
                return null;

            var uploadOffset = (uploadEnd + PlacementAlignment - 1) & ~(PlacementAlignment - 1);
            var rowPitch = (rowBytes + RowPitchAlignment - 1) & ~(RowPitchAlignment - 1);

            mips[i] = new TextureMipUpload(
                blocksWide * blockDimension,
                blocksHigh * blockDimension,
                blocksHigh,
                rowBytes,
                sourceOffset,
                uploadOffset,
                rowPitch);

            sourceOffset += (int)mipBytes;
            uploadEnd = uploadOffset + (ulong)rowPitch * (ulong)blocksHigh;
        }

        return new TextureUploadLayout(mips, uploadEnd);
    }

    public void CopyTo(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        foreach (var mip in Mips)
        {
            for (var row = 0; row < mip.RowCount; row++)
            {
                source.Slice(mip.SourceOffset + row * mip.RowBytes, mip.RowBytes)
                    .CopyTo(destination[((int)mip.UploadOffset + row * mip.UploadRowPitch)..]);
            }
        }
    }

    private static (int Dimension, int Bytes) GetBlock(TextureFormat format) => format switch
    {
        TextureFormat.R8G8B8A8Unorm => (1, 4),
        TextureFormat.BC1Unorm or TextureFormat.BC4Unorm => (4, 8),
        TextureFormat.BC2Unorm or TextureFormat.BC3Unorm or TextureFormat.BC5Unorm => (4, 16),
        _ => (1, 0)
    };
}

public readonly record struct TextureMipUpload(
    int Width,
    int Height,
    int RowCount,
    int RowBytes,
    int SourceOffset,
    ulong UploadOffset,
    int UploadRowPitch);
