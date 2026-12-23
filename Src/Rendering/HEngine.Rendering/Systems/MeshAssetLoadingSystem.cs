using HEngine.Assets.Assets;
using HEngine.Core.Contracts;
using HEngine.Core.Managers;
using HEngine.Core.Primitives;
using HEngine.Rendering.Components;
using HEngine.Rendering.Data;
using Microsoft.Extensions.Logging;

namespace HEngine.Rendering.Systems;

public class MeshAssetLoadingSystem : ISystem
{
    private readonly AssetManager _assetManager;
    private readonly ILogger<MeshAssetLoadingSystem>? _logger;
    private readonly Dictionary<Entity, PendingLoad> _pendingLoads = new();
    private readonly List<Entity> _completedLoads = [];
    private WorldManager? _world;
    private bool _disposed;

    public MeshAssetLoadingSystem(AssetManager assetManager, ILogger<MeshAssetLoadingSystem>? logger = null)
    {
        _assetManager = assetManager ?? throw new ArgumentNullException(nameof(assetManager));
        _logger = logger;
    }

    public void Initialize(WorldManager world)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
    }

    public void Update(float deltaTime)
    {
        if (_disposed || _world == null)
            return;

        if (_pendingLoads.Count > 0)
            ApplyCompletedLoads(_world);

        StartRequestedLoads(_world);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _pendingLoads.Clear();
        _completedLoads.Clear();
        _world = null;
        _disposed = true;
    }

    private void StartRequestedLoads(WorldManager world)
    {
        foreach (var item in world.CreateQuery<MeshAsset>())
        {
            ref var asset = ref item.Component1;

            if (asset.LoadState != AssetLoadState.NotLoaded || _pendingLoads.ContainsKey(item.Entity))
                continue;

            asset.LoadState = AssetLoadState.Loading;
            _pendingLoads[item.Entity] = new PendingLoad(asset.AssetId, _assetManager.LoadMeshAsync(asset.AssetId));
        }
    }

    private void ApplyCompletedLoads(WorldManager world)
    {
        _completedLoads.Clear();

        foreach (var (entity, pending) in _pendingLoads)
        {
            if (!pending.Task.IsCompleted)
                continue;

            _completedLoads.Add(entity);
            ApplyResult(world, entity, pending);
        }

        foreach (var entity in _completedLoads)
            _pendingLoads.Remove(entity);
    }

    private void ApplyResult(WorldManager world, Entity entity, PendingLoad pending)
    {
        if (!world.HasComponent<MeshAsset>(entity))
            return;

        ref var asset = ref world.GetComponent<MeshAsset>(entity);
        if (asset.LoadState != AssetLoadState.Loading || !asset.AssetId.Equals(pending.AssetId))
            return;

        if (!pending.Task.IsCompletedSuccessfully)
        {
            Fail(ref asset, pending.Task.Exception?.GetBaseException().Message ?? "Mesh load was cancelled.");
            return;
        }

        var mesh = pending.Task.Result;
        if (FindDefect(mesh) is { } defect)
        {
            Fail(ref asset, $"{defect} File: {_assetManager.ResolvePath(pending.AssetId)}");
            return;
        }

        asset.Vertices = mesh.Vertices;
        asset.Indices = mesh.Indices;
        asset.LoadState = AssetLoadState.Loaded;
        asset.ErrorMessage = null;
    }

    private void Fail(ref MeshAsset asset, string message)
    {
        asset.LoadState = AssetLoadState.Failed;
        asset.ErrorMessage = message;

        if (_logger?.IsEnabled(LogLevel.Warning) == true)
            _logger.LogWarning("Mesh asset {AssetId} will not be drawn: {Reason}", asset.AssetId, message);
    }

    private static string? FindDefect(LoadedMesh mesh)
    {
        if (mesh.Vertices.Length > MeshLimits.MaxVertices || mesh.Indices.Length > MeshLimits.MaxIndices)
        {
            return $"Mesh has {mesh.Vertices.Length} vertices and {mesh.Indices.Length} indices; " +
                   $"the limits are {MeshLimits.MaxVertices} and {MeshLimits.MaxIndices}.";
        }

        if (mesh.Indices.Length == 0 || mesh.Indices.Length % 3 != 0)
            return $"Mesh has {mesh.Indices.Length} indices, which do not form whole triangles.";

        foreach (var index in mesh.Indices)
        {
            if (index >= mesh.Vertices.Length)
                return $"Mesh index {index} is out of range for {mesh.Vertices.Length} vertices.";
        }

        return null;
    }

    private readonly record struct PendingLoad(AssetId AssetId, Task<LoadedMesh> Task);
}
