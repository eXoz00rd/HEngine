using HEngine.Assets.Assets;
using HEngine.Core.Contracts;
using HEngine.Core.Managers;
using HEngine.Core.Primitives;
using HEngine.Rendering.Components;

namespace HEngine.Rendering.Systems;

public class MeshAssetLoadingSystem : ISystem
{
    private readonly AssetManager _assetManager;
    private readonly Dictionary<Entity, PendingLoad> _pendingLoads = new();
    private readonly List<Entity> _completedLoads = [];
    private WorldManager? _world;
    private bool _disposed;

    public MeshAssetLoadingSystem(AssetManager assetManager)
    {
        _assetManager = assetManager ?? throw new ArgumentNullException(nameof(assetManager));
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

    private static void ApplyResult(WorldManager world, Entity entity, PendingLoad pending)
    {
        if (!world.HasComponent<MeshAsset>(entity))
            return;

        ref var asset = ref world.GetComponent<MeshAsset>(entity);
        if (asset.LoadState != AssetLoadState.Loading || !asset.AssetId.Equals(pending.AssetId))
            return;

        if (!pending.Task.IsCompletedSuccessfully)
        {
            asset.LoadState = AssetLoadState.Failed;
            asset.ErrorMessage = pending.Task.Exception?.GetBaseException().Message ?? "Mesh load was cancelled.";
            return;
        }

        var mesh = pending.Task.Result;
        asset.Vertices = mesh.Vertices;
        asset.Indices = mesh.Indices;
        asset.LoadState = AssetLoadState.Loaded;
        asset.ErrorMessage = null;
    }

    private readonly record struct PendingLoad(AssetId AssetId, Task<LoadedMesh> Task);
}
