using System.Numerics;

namespace HEngine.Rendering.Data;

public static class ScreenProjection
{
    public static Matrix4x4 Create(Vector2 viewportSize)
    {
        if (viewportSize.X <= 0f || viewportSize.Y <= 0f)
            throw new ArgumentOutOfRangeException(nameof(viewportSize), viewportSize, "Viewport size must be positive.");

        return Matrix4x4.CreateOrthographicOffCenter(0f, viewportSize.X, viewportSize.Y, 0f, 0f, 1f);
    }
}
