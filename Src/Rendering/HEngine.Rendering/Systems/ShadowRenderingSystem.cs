using System.Numerics;
using HEngine.Core.Components.Rendering;
using HEngine.Core.Components.Transform;
using HEngine.Core.Contracts;
using HEngine.Rendering.Shadows;
using HEngine.Core.Managers;
using HEngine.Core.Rendering.Contracts;
using HEngine.Core.Rendering.Data;
using HEngine.ECS.Queries;
using HEngine.Rendering.Components;
using HEngine.Rendering.Data;

namespace HEngine.Rendering.Systems;

/// <summary>
/// Renders all shadow-casting entities into CSM cascade depth textures for a directional light.
/// </summary>
public class ShadowRenderingSystem : ISystem
{
    private bool _disposed;
    private bool _isInitialized;
    private WorldManager _world = null!;
    private QueryBuilder _queryBuilder = null!;
    private IShadowRenderer? _shadowRenderer;

    public void Initialize(WorldManager worldManager)
    {
        _world = worldManager;
        _queryBuilder = new QueryBuilder(worldManager.ComponentManager, worldManager.EntityManager);
        _isInitialized = true;
    }

    public void SetShadowRenderer(IShadowRenderer? renderer)
    {
        _shadowRenderer = renderer;
    }

    /// <summary>
    /// Whether a real shadow renderer has been wired via <see cref="SetShadowRenderer"/>.
    /// Callers should skip the shadow pass entirely when this is false instead of paying for
    /// light gathering and cascade-split computation that <see cref="RenderShadows"/> would discard.
    /// </summary>
    public bool HasShadowRenderer => _shadowRenderer is not null;

    /// <summary>
    /// Executes the full CSM shadow pass for a single directional light.
    /// </summary>
    public void RenderShadows(
        in Camera camera,
        Vector3 lightDirection,
        ReadOnlySpan<float> cascadeSplits,
        int resolution)
    {
        if (_disposed) return;

        if (!_isInitialized)
        {
            throw new InvalidOperationException("ShadowRenderingSystem must be initialized before calling RenderShadows.");
        }

        if (_shadowRenderer is null) return;

        int cascadeCount = cascadeSplits.Length;
        var lightVPs = new Matrix4x4[cascadeCount];

        float prevSplit = camera.NearPlane;
        for (int i = 0; i < cascadeCount; i++)
        {
            float farSplit = cascadeSplits[i];
            var corners = ShadowUtils.GetFrustumCornersWorldSpace(camera, prevSplit, farSplit);
            // Renamed variable from lightVP to lightVp to match naming conventions (SonarQube fix)
            var lightVp = ShadowUtils.ComputeDirectionalLightVP(lightDirection, corners); 
            lightVPs[i] = ShadowUtils.SnapToTexelGrid(lightVp, resolution);
            prevSplit = farSplit;
        }

        for (int cascade = 0; cascade < cascadeCount; cascade++)
        {
            _shadowRenderer.BeginShadowPass(cascade, lightVPs[cascade], resolution);
            RenderShadowCasters();
            _shadowRenderer.EndShadowPass();
        }

        _shadowRenderer.BindShadowResources(lightVPs, cascadeSplits);
    }

    private void RenderShadowCasters()
    {
        var query = _queryBuilder.With<Transform, Mesh, Renderable>();
        foreach (var (entity, transform, mesh, renderable) in query)
        {
            if (!renderable.CastShadows) continue;
            if (_world.HasComponent<Culled>(entity)) continue;

            var worldMatrix = transform.GetWorldMatrix(_world);

            var (vertices, indices) = PrimitiveGeometryCache.Get(mesh.VertexArrayId);

            _shadowRenderer!.RenderDepthOnlyMesh(worldMatrix, FlattenPositions(vertices, mesh.Color), indices);
        }

        foreach (var (entity, transform, asset, renderable) in _queryBuilder.With<Transform, MeshAsset, Renderable>())
        {
            if (!asset.IsLoaded || !renderable.CastShadows || _world.HasComponent<Culled>(entity))
                continue;

            _shadowRenderer!.RenderDepthOnlyMesh(transform.GetWorldMatrix(_world), asset.VertexFloats, asset.Indices);
        }
    }

    private static float[] FlattenPositions(ReadOnlySpan<Vertex3D> vertices, Vector4 color)
    {
        var result = new float[vertices.Length * 12];
        var o = 0;
        for (int i = 0; i < vertices.Length; i++)
        {
            var v = vertices[i];
            result[o++] = v.Position.X;
            result[o++] = v.Position.Y;
            result[o++] = v.Position.Z;
            result[o++] = v.Normal.X;
            result[o++] = v.Normal.Y;
            result[o++] = v.Normal.Z;
            result[o++] = v.TexCoord.X;
            result[o++] = v.TexCoord.Y;
            result[o++] = color.X;
            result[o++] = color.Y;
            result[o++] = color.Z;
            result[o++] = color.W;
        }
        return result;
    }

    public void Update(float deltaTime) { }

    protected virtual void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            if (disposing)
            {
                // Cleanup managed resources: dispose IDisposable objects and nullify references.
                if (_shadowRenderer != null) 
                {
                    (_shadowRenderer as IDisposable)?.Dispose();
                    _shadowRenderer = null;
                }

                _queryBuilder = null!; // Nullify reference for GC
            }

            // Cleanup unmanaged resources: nullify non-managed references.
            _world = null!;
            _disposed = true;
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }
}