using System.Numerics;
using HEngine.Core.Components.Transform;
using HEngine.Core.Managers;
using HEngine.Core.Rendering.Contracts;
using HEngine.Core.Rendering.Data;
using HEngine.Rendering.Components;
using HEngine.Rendering.Systems;
using HEngine.Rendering.Systems.Implementations;
using Microsoft.Extensions.Logging.Abstractions;

namespace HEngine.Rendering.Tests.Systems;

file sealed class RecordingRenderer : IRenderer
{
    public List<string> Calls { get; } = [];
    public List<(Vector2 Position, Vector2 Size)> Sprites { get; } = [];
    public bool IsInitialized => true;
    public bool ShouldClose => false;

    public void DrawSprite(Vector2 position, Vector2 size, Vector4 color)
    {
        Calls.Add("sprite");
        Sprites.Add((position, size));
    }

    public void DrawMesh(Matrix4x4 transform, ReadOnlySpan<float> vertices, ReadOnlySpan<uint> indices, MaterialData? material = null)
        => Calls.Add("mesh");

    public void FlushBatch() => Calls.Add("flush");
    public void Initialize(int width, int height, string title) { }
    public bool BeginFrame() => true;
    public void EndFrame() { }
    public void Clear(Vector4 clearColor) { }
    public void Present() { }
    public void PollEvents() { }
    public void SetViewMatrix(Matrix4x4 viewMatrix) { }
    public void SetProjectionMatrix(Matrix4x4 projectionMatrix) { }
    public void SetLights(ReadOnlySpan<LightData> lights) { }
    public void Run() { }
    public void Dispose() { }
}

file sealed class RecordingContext : IRenderContext
{
    public RecordingContext(IRenderer renderer) => Renderer = renderer;

    public IRenderer Renderer { get; }
    public Matrix4x4 ViewMatrix { get; set; } = Matrix4x4.Identity;
    public Matrix4x4 ProjectionMatrix { get; set; } = Matrix4x4.Identity;
    public Vector4 ClearColor { get; set; }
}

public class SpriteRenderingSystemTests
{
    [Theory]
    [InlineData(0f, 0f, 1f, 1f, 100f, 50f, 40f, 20f)]
    [InlineData(0.5f, 0.5f, 1f, 1f, 80f, 40f, 40f, 20f)]
    [InlineData(1f, 1f, 1f, 1f, 60f, 30f, 40f, 20f)]
    [InlineData(0.5f, 0.5f, 2f, 3f, 60f, 20f, 80f, 60f)]
    public void Render_AppliesOriginAndScale(float originX, float originY, float scaleX, float scaleY,
        float left, float top, float width, float height)
    {
        using var world = new WorldManager(new SystemManager());
        using var system = new SpriteRenderingSystem();
        system.Initialize(world);
        AddSprite(world, new Vector2(scaleX, scaleY), new Vector2(originX, originY));
        var renderer = new RecordingRenderer();

        system.Render(new RecordingContext(renderer));

        var sprite = Assert.Single(renderer.Sprites);
        Assert.Equal(new Vector2(left, top), sprite.Position);
        Assert.Equal(new Vector2(width, height), sprite.Size);
    }

    [Fact]
    public void RenderingSystem_DrawsSpritesOnlyInTheOverlay()
    {
        using var world = new WorldManager(new SystemManager());
        using var system = new RenderingSystem(new SpriteRenderingSystem(), new MeshRenderingSystem(),
            NullLogger<RenderingSystem>.Instance);
        system.Initialize(world);
        AddSprite(world, Vector2.One, Vector2.Zero);
        var mesh = world.CreateEntity();
        world.AddComponent(mesh, new Transform(Vector3.Zero));
        world.AddComponent(mesh, new Mesh(1, 36));
        var renderer = new RecordingRenderer();

        var context = new RecordingContext(renderer);

        system.Render(context);
        Assert.Equal(["mesh"], renderer.Calls);

        system.RenderOverlay(context);
        Assert.Equal(["mesh", "sprite", "flush"], renderer.Calls);
    }

    private static void AddSprite(WorldManager world, Vector2 scale, Vector2 origin)
    {
        var entity = world.CreateEntity();
        world.AddComponent(entity, new Transform2D(new Vector2(100, 50), 0f, scale));
        world.AddComponent(entity, new Sprite(new Vector2(40, 20), Vector4.One, origin: origin));
    }
}
