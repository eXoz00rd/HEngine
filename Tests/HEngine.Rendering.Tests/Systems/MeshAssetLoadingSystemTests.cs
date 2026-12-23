using System.Numerics;
using HEngine.Assets.Assets;
using HEngine.Core.Managers;
using HEngine.Core.Primitives;
using HEngine.Core.Rendering.Data;
using HEngine.Rendering.Components;
using HEngine.Rendering.Data;
using HEngine.Rendering.Systems;

namespace HEngine.Rendering.Tests.Systems;

public class MeshAssetLoadingSystemTests : IDisposable
{
    private readonly AssetManager _assetManager;
    private readonly MeshAssetLoadingSystem _system;
    private readonly WorldManager _world;

    public MeshAssetLoadingSystemTests()
    {
        _world = new WorldManager(new SystemManager());
        _assetManager = CreateMockAssetManager();
        _system = new MeshAssetLoadingSystem(_assetManager);
        _system.Initialize(_world);
    }

    public void Dispose()
    {
        _system.Dispose();
        _assetManager.Dispose();
        _world.Dispose();
    }

    [Fact]
    public async Task Update_WithNotLoadedAsset_StartsLoading()
    {
        var entity = _world.CreateEntity();
        _world.AddComponent(entity, new MeshAsset(_assetManager.Import("test.mesh")));

        _system.Update(0.016f);

        await Task.Delay(50);

        var asset = _world.GetComponent<MeshAsset>(entity);
        Assert.True(asset.LoadState == AssetLoadState.Loading || asset.LoadState == AssetLoadState.Loaded);
    }

    [Fact]
    public async Task Update_WaitsForLoad_AssetBecomesLoaded()
    {
        var entity = _world.CreateEntity();
        _world.AddComponent(entity, new MeshAsset(_assetManager.Import("test.mesh")));

        _system.Update(0.016f);

        await Task.Delay(200);
        _system.Update(0.016f);

        var asset = _world.GetComponent<MeshAsset>(entity);
        Assert.Equal(AssetLoadState.Loaded, asset.LoadState);
        Assert.NotNull(asset.Vertices);
        Assert.NotNull(asset.Indices);
        Assert.True(asset.IsLoaded);
    }

    [Fact]
    public async Task Update_WithFailingLoad_AssetStateIsFailed()
    {
        var failingAssetManager = new AssetManager(async path =>
        {
            await Task.Delay(10);
            throw new FileNotFoundException("Test file not found");
        });

        var system = new MeshAssetLoadingSystem(failingAssetManager);
        system.Initialize(_world);

        var entity = _world.CreateEntity();
        _world.AddComponent(entity, new MeshAsset(failingAssetManager.Import("nonexistent.mesh")));

        system.Update(0.016f);

        await Task.Delay(200);
        system.Update(0.016f);

        var asset = _world.GetComponent<MeshAsset>(entity);
        Assert.Equal(AssetLoadState.Failed, asset.LoadState);
        Assert.True(asset.HasFailed);
        Assert.NotNull(asset.ErrorMessage);

        system.Dispose();
        failingAssetManager.Dispose();
    }

    [Fact]
    public async Task Update_MultipleEntities_AllLoadConcurrently()
    {
        var entities = new List<Entity>();

        for (var i = 0; i < 5; i++)
        {
            var entity = _world.CreateEntity();
            _world.AddComponent(entity, new MeshAsset(_assetManager.Import($"mesh{i}.mesh")));
            entities.Add(entity);
        }

        _system.Update(0.016f);

        await Task.Delay(300);
        _system.Update(0.016f);

        foreach (var entity in entities)
        {
            if (_world.HasComponent<MeshAsset>(entity))
            {
                var asset = _world.GetComponent<MeshAsset>(entity);
                Assert.Equal(AssetLoadState.Loaded, asset.LoadState);
            }
        }
    }

    [Fact]
    public void Initialize_WithNullWorld_ThrowsArgumentNullException()
    {
        var system = new MeshAssetLoadingSystem(_assetManager);
        Assert.Throws<ArgumentNullException>(() => system.Initialize(null!));
    }

    [Fact]
    public void Constructor_WithNullAssetManager_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new MeshAssetLoadingSystem(null!));
    }

    [Fact]
    public async Task Update_CompletedLoad_IsAppliedOnlyByTheNextUpdate()
    {
        var entity = _world.CreateEntity();
        var id = _assetManager.Import("test.mesh");
        _world.AddComponent(entity, new MeshAsset(id));

        _system.Update(0.016f);
        await _assetManager.LoadMeshAsync(id);
        await Task.Delay(50);

        Assert.Equal(AssetLoadState.Loading, _world.GetComponent<MeshAsset>(entity).LoadState);

        _system.Update(0.016f);

        Assert.Equal(AssetLoadState.Loaded, _world.GetComponent<MeshAsset>(entity).LoadState);
    }

    [Fact]
    public async Task Update_AssetReplacedWhileLoading_LoadsTheReplacement()
    {
        var releaseFirst = new TaskCompletionSource();
        using var assetManager = new AssetManager(async path =>
        {
            if (path.EndsWith("first.mesh", StringComparison.Ordinal))
            {
                await releaseFirst.Task;
                return new LoadedMesh(CreateTestVertices(), [0]);
            }

            return new LoadedMesh(CreateTestVertices(), [0, 1, 2]);
        });
        using var system = new MeshAssetLoadingSystem(assetManager);
        system.Initialize(_world);

        var entity = _world.CreateEntity();
        _world.AddComponent(entity, new MeshAsset(assetManager.Import("first.mesh")));
        system.Update(0.016f);

        var replacementId = assetManager.Import("second.mesh");
        _world.SetComponent(entity, new MeshAsset(replacementId));
        releaseFirst.SetResult();
        await Task.Delay(200);
        system.Update(0.016f);
        await Task.Delay(200);
        system.Update(0.016f);

        var asset = _world.GetComponent<MeshAsset>(entity);
        Assert.Equal(replacementId, asset.AssetId);
        Assert.Equal(AssetLoadState.Loaded, asset.LoadState);
        Assert.Equal(3, asset.Indices!.Length);
    }

    [Fact]
    public async Task Update_AfterEntityRemoved_DoesNotCrash()
    {
        var entity = _world.CreateEntity();
        _world.AddComponent(entity, new MeshAsset(_assetManager.Import("test.mesh")));

        _system.Update(0.016f);
        _world.DestroyEntity(entity);

        await Task.Delay(200);

        _system.Update(0.016f);
    }

    [Fact]
    public async Task Update_SameAssetMultipleTimes_UsesCache()
    {
        var loadCount = 0;
        var countingAssetManager = new AssetManager(async path =>
        {
            Interlocked.Increment(ref loadCount);
            await Task.Delay(50);
            return new LoadedMesh(CreateTestVertices(), new uint[] { 0, 1, 2 });
        });
        var assetId = countingAssetManager.Import("same.mesh");

        var system = new MeshAssetLoadingSystem(countingAssetManager);
        system.Initialize(_world);

        var entity1 = _world.CreateEntity();
        var entity2 = _world.CreateEntity();
        var entity3 = _world.CreateEntity();

        _world.AddComponent(entity1, new MeshAsset(assetId));
        _world.AddComponent(entity2, new MeshAsset(assetId));
        _world.AddComponent(entity3, new MeshAsset(assetId));

        system.Update(0.016f);

        await Task.Delay(300);
        system.Update(0.016f);

        Assert.Equal(1, loadCount);

        var asset1 = _world.GetComponent<MeshAsset>(entity1);
        var asset2 = _world.GetComponent<MeshAsset>(entity2);
        var asset3 = _world.GetComponent<MeshAsset>(entity3);

        Assert.Equal(AssetLoadState.Loaded, asset1.LoadState);
        Assert.Equal(AssetLoadState.Loaded, asset2.LoadState);
        Assert.Equal(AssetLoadState.Loaded, asset3.LoadState);

        system.Dispose();
        countingAssetManager.Dispose();
    }

    [Fact]
    public void MeshAsset_IsLoaded_ReturnsTrueWhenLoadedWithData()
    {
        var asset = new MeshAsset(_assetManager.Import("test.mesh"))
        {
            LoadState = AssetLoadState.Loaded,
            Vertices = CreateTestVertices(),
            Indices = new uint[] { 0, 1, 2 }
        };

        Assert.True(asset.IsLoaded);
    }

    [Fact]
    public void MeshAsset_IsLoaded_ReturnsFalseWhenNotLoaded()
    {
        var asset = new MeshAsset(_assetManager.Import("test.mesh"));

        Assert.False(asset.IsLoaded);
    }

    [Fact]
    public void MeshAsset_HasFailed_ReturnsTrueWhenFailed()
    {
        var asset = new MeshAsset(_assetManager.Import("test.mesh"))
        {
            LoadState = AssetLoadState.Failed,
            ErrorMessage = "Test error"
        };

        Assert.True(asset.HasFailed);
    }

    [Fact]
    public void MeshAsset_IsLoading_ReturnsTrueWhenLoading()
    {
        var asset = new MeshAsset(_assetManager.Import("test.mesh"))
        {
            LoadState = AssetLoadState.Loading
        };

        Assert.True(asset.IsLoading);
    }

    [Fact]
    public void MeshAsset_Constructor_KeepsGivenAssetId()
    {
        var id = AssetId.New();

        var asset = new MeshAsset(id);

        Assert.Equal(id, asset.AssetId);
    }

    [Fact]
    public async Task Dispose_WhileLoading_LeavesTheSharedAssetManagerUsable()
    {
        var id = _assetManager.Import("test.mesh");
        var entity = _world.CreateEntity();
        _world.AddComponent(entity, new MeshAsset(id));

        _system.Update(0.016f);
        _system.Dispose();

        var mesh = await _assetManager.LoadMeshAsync(id);

        Assert.NotNull(mesh);
        Assert.Equal(AssetLoadState.Loading, _world.GetComponent<MeshAsset>(entity).LoadState);
    }

    [Fact]
    public async Task Update_RapidSuccessiveCalls_DoesNotStartDuplicateLoads()
    {
        var entity = _world.CreateEntity();
        _world.AddComponent(entity, new MeshAsset(_assetManager.Import("test.mesh")));

        _system.Update(0.016f);
        _system.Update(0.016f);
        _system.Update(0.016f);

        await Task.Delay(200);
        _system.Update(0.016f);

        var asset = _world.GetComponent<MeshAsset>(entity);
        Assert.Equal(AssetLoadState.Loaded, asset.LoadState);
    }

    [Theory]
    [InlineData(MeshLimits.MaxVertices + 1, 3, 0u, "limits")]
    [InlineData(3, MeshLimits.MaxIndices + 3, 0u, "limits")]
    [InlineData(3, 0, 0u, "whole triangles")]
    [InlineData(3, 4, 0u, "whole triangles")]
    [InlineData(3, 3, 3u, "out of range")]
    public void Update_WithUndrawableMesh_AssetStateIsFailed(int vertexCount, int indexCount, uint index, string expectedMessage)
    {
        var indices = new uint[indexCount];
        Array.Fill(indices, index);
        using var assetManager = new AssetManager(_ => Task.FromResult(new LoadedMesh(new Vertex3D[vertexCount], indices)));
        using var system = new MeshAssetLoadingSystem(assetManager);
        system.Initialize(_world);

        var entity = _world.CreateEntity();
        _world.AddComponent(entity, new MeshAsset(assetManager.Import("undrawable.mesh")));

        SpinWait.SpinUntil(() =>
        {
            system.Update(0.016f);
            return !_world.GetComponent<MeshAsset>(entity).IsLoading;
        }, TimeSpan.FromSeconds(5));

        var asset = _world.GetComponent<MeshAsset>(entity);
        Assert.True(asset.HasFailed);
        Assert.Null(asset.Vertices);
        Assert.Contains(expectedMessage, asset.ErrorMessage);
        Assert.Contains("undrawable.mesh", asset.ErrorMessage);
    }

    [Fact]
    public void MeshAsset_VertexFloats_FollowTheRendererLayout()
    {
        var asset = new MeshAsset(AssetId.New())
        {
            Vertices = [new Vertex3D(new Vector3(1, 2, 3), new Vector3(4, 5, 6), new Vector2(7, 8), new Vector4(9, 10, 11, 12))]
        };

        Assert.Equal([1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f, 9f, 10f, 11f, 12f], asset.VertexFloats.ToArray());
        Assert.True(new MeshAsset(AssetId.New()).VertexFloats.IsEmpty);
    }

    private static AssetManager CreateMockAssetManager()
    {
        return new AssetManager(path =>
        {
            return Task.FromResult(new LoadedMesh(CreateTestVertices(), new uint[] { 0, 1, 2, 2, 1, 0 }));
        });
    }

    private static Vertex3D[] CreateTestVertices()
    {
        return new[]
        {
            new Vertex3D(
                new Vector3(0, 0, 0),
                new Vector3(0, 1, 0),
                new Vector2(0, 0),
                new Vector4(1, 0, 0, 1)
            ),
            new Vertex3D(
                new Vector3(1, 0, 0),
                new Vector3(0, 1, 0),
                new Vector2(1, 0),
                new Vector4(0, 1, 0, 1)
            ),
            new Vertex3D(
                new Vector3(0, 0, 1),
                new Vector3(0, 1, 0),
                new Vector2(0, 1),
                new Vector4(0, 0, 1, 1)
            )
        };
    }
}
