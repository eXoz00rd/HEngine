using System.Numerics;
using HEngine.Rendering.Data;

namespace HEngine.Rendering.Tests.Data;

public class ScreenProjectionTests
{
    [Theory]
    [InlineData(0, 0, -1, 1)]
    [InlineData(1280, 0, 1, 1)]
    [InlineData(0, 720, -1, -1)]
    [InlineData(1280, 720, 1, -1)]
    [InlineData(640, 360, 0, 0)]
    public void Create_MapsPixelsToClipSpace(float x, float y, float clipX, float clipY)
    {
        var clip = Vector4.Transform(new Vector4(x, y, 0, 1), ScreenProjection.Create(new Vector2(1280, 720)));

        Assert.Equal(clipX, clip.X, 5);
        Assert.Equal(clipY, clip.Y, 5);
        Assert.InRange(clip.Z, 0f, 1f);
        Assert.Equal(1f, clip.W, 5);
    }

    [Theory]
    [InlineData(0, 720)]
    [InlineData(1280, 0)]
    public void Create_WithEmptyViewport_Throws(float width, float height)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ScreenProjection.Create(new Vector2(width, height)));
    }
}
