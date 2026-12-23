using HEngine.Rendering.Assets;
using HEngine.Rendering.Direct3D12.Resources;

namespace HEngine.Rendering.D3D12.Tests.Resources;

public class TextureUploadLayoutTests
{
    [Fact(DisplayName = "Uncompressed mips get aligned rows and aligned placements")]
    public void Uncompressed_Mips_Are_Aligned()
    {
        var layout = TextureUploadLayout.TryCreate(TextureFormat.R8G8B8A8Unorm, 65, 2, 2, 65 * 2 * 4 + 32 * 4);

        Assert.NotNull(layout);
        Assert.Equal(new TextureMipUpload(65, 2, 2, 260, 0, 0, 512), layout.Mips[0]);
        Assert.Equal(new TextureMipUpload(32, 1, 1, 128, 520, 1024, 256), layout.Mips[1]);
        Assert.Equal(1280ul, layout.TotalSize);
    }

    [Theory(DisplayName = "Compressed mips are measured in whole 4x4 blocks")]
    [InlineData(TextureFormat.BC1Unorm, 8)]
    [InlineData(TextureFormat.BC2Unorm, 16)]
    [InlineData(TextureFormat.BC3Unorm, 16)]
    [InlineData(TextureFormat.BC4Unorm, 8)]
    [InlineData(TextureFormat.BC5Unorm, 16)]
    public void Compressed_Mips_Use_Blocks(TextureFormat format, int blockBytes)
    {
        var layout = TextureUploadLayout.TryCreate(format, 8, 8, 3, blockBytes * 6);

        Assert.NotNull(layout);
        Assert.Equal(new TextureMipUpload(8, 8, 2, blockBytes * 2, 0, 0, 256), layout.Mips[0]);
        Assert.Equal(new TextureMipUpload(4, 4, 1, blockBytes, blockBytes * 4, 512, 256), layout.Mips[1]);
        Assert.Equal(new TextureMipUpload(4, 4, 1, blockBytes, blockBytes * 5, 1024, 256), layout.Mips[2]);
    }

    [Fact(DisplayName = "CopyTo places every source row at its aligned position")]
    public void CopyTo_Places_Rows()
    {
        var source = Enumerable.Range(1, 20).Select(value => (byte)value).ToArray();
        var layout = TextureUploadLayout.TryCreate(TextureFormat.R8G8B8A8Unorm, 2, 2, 2, source.Length)!;
        var destination = new byte[layout.TotalSize];

        layout.CopyTo(source, destination);

        Assert.Equal(source[..8], destination[..8]);
        Assert.Equal(source[8..16], destination[256..264]);
        Assert.Equal(source[16..20], destination[512..516]);
        Assert.Equal(source.Sum(value => value), destination.Sum(value => value));
    }

    [Fact(DisplayName = "Data shorter than the declared mips is rejected")]
    public void Truncated_Data_Is_Rejected()
    {
        Assert.Null(TextureUploadLayout.TryCreate(TextureFormat.R8G8B8A8Unorm, 4, 4, 1, 63));
        Assert.Null(TextureUploadLayout.TryCreate(TextureFormat.BC1Unorm, 8, 8, 2, 32));
    }

    [Fact(DisplayName = "An unknown format is rejected")]
    public void Unknown_Format_Is_Rejected()
    {
        Assert.Null(TextureUploadLayout.TryCreate(TextureFormat.Unknown, 4, 4, 1, 64));
    }
}
