using System.Numerics;
using HEngine.Rendering.Data;
using Xunit;

namespace HEngine.Rendering.Tests.Data;

public class PrimitiveGeometryCacheTests
{
    [Fact(DisplayName = "Get returns the same cached arrays for repeated calls with the same id")]
    public void Get_ReturnsSameArrays_ForRepeatedCalls()
    {
        var (verticesA, indicesA) = PrimitiveGeometryCache.Get(1);
        var (verticesB, indicesB) = PrimitiveGeometryCache.Get(1);

        Assert.Same(verticesA, verticesB);
        Assert.Same(indicesA, indicesB);
    }

    [Theory(DisplayName = "Get produces the expected geometry for each supported primitive id")]
    [InlineData(1u, 24, 36)]
    [InlineData(2u, 4, 6)]
    public void Get_ProducesExpectedGeometry_ForCubeAndPlane(uint vertexArrayId, int expectedVertexCount, int expectedIndexCount)
    {
        var (vertices, indices) = PrimitiveGeometryCache.Get(vertexArrayId);

        Assert.Equal(expectedVertexCount, vertices.Length);
        Assert.Equal(expectedIndexCount, indices.Length);
    }

    [Fact(DisplayName = "Get produces sphere geometry for id 3")]
    public void Get_ProducesSphereGeometry_ForId3()
    {
        var (vertices, indices) = PrimitiveGeometryCache.Get(3);

        Assert.NotEmpty(vertices);
        Assert.NotEmpty(indices);
    }

    [Theory(DisplayName = "Every triangle of every primitive is counter-clockwise seen from outside")]
    [InlineData(1u)]
    [InlineData(2u)]
    [InlineData(3u)]
    public void Get_ProducesCounterClockwiseTriangles(uint vertexArrayId)
    {
        var (vertices, indices) = PrimitiveGeometryCache.Get(vertexArrayId);

        for (var i = 0; i < indices.Length; i += 3)
        {
            var a = vertices[indices[i]];
            var b = vertices[indices[i + 1]];
            var c = vertices[indices[i + 2]];

            var faceNormal = Vector3.Cross(b.Position - a.Position, c.Position - a.Position);

            Assert.True(Vector3.Dot(faceNormal, a.Normal + b.Normal + c.Normal) > 0f, $"Triangle {i / 3} faces inward");
        }
    }

    [Fact(DisplayName = "Get throws for an unsupported primitive id instead of silently substituting a cube")]
    public void Get_Throws_ForUnsupportedId()
    {
        Assert.Throws<NotSupportedException>(() => PrimitiveGeometryCache.Get(999));
    }
}
