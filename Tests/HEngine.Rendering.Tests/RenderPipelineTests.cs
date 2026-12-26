using System;
using System.Numerics;
using HEngine.Core.Components.Rendering;
using HEngine.Rendering.Configuration;
using HEngine.Core.Managers;
using HEngine.Core.Rendering.Contracts;
using HEngine.Core.Rendering.Data;
using HEngine.Rendering;
using HEngine.Rendering.Components;
using HEngine.Rendering.Contracts;
using HEngine.Rendering.Factories;
using HEngine.Rendering.Managers;
using HEngine.Rendering.PostProcessing;
using HEngine.Rendering.Systems;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace HEngine.Rendering.Tests
{
    file sealed class FakeRenderer : IRenderer
    {
        public bool IsInitialized { get; private set; }
        public bool ShouldClose { get; private set; }

        public Matrix4x4? LastViewMatrix { get; private set; }
        public Matrix4x4? LastProjectionMatrix { get; private set; }
        public LightData[]? LastLights { get; private set; }

        public void Initialize(int width, int height, string title)
        {
            IsInitialized = true;
        }

        public Func<bool> FrameStart { get; init; } = () => true;
        public int EndFrameCallCount { get; private set; }

        public bool BeginFrame() => FrameStart();
        public void EndFrame() => EndFrameCallCount++;
        public void Clear(Vector4 clearColor) { }
        public void Present() { }
        public void PollEvents() { }

        public void SetViewMatrix(Matrix4x4 viewMatrix)
        {
            LastViewMatrix = viewMatrix;
        }

        public void SetProjectionMatrix(Matrix4x4 projectionMatrix)
        {
            LastProjectionMatrix = projectionMatrix;
        }

        public void SetLights(ReadOnlySpan<LightData> lights)
        {
            LastLights = lights.ToArray();
        }

        public void DrawSprite(Vector2 position, Vector2 size, Vector4 color) { }

        public void FlushBatch() { }

        public void DrawMesh(Matrix4x4 transform, ReadOnlySpan<float> vertices, ReadOnlySpan<uint> indices, MaterialData? material = null) { }

        public void Run() { }

        public void Dispose() { }
    }

    file sealed class FakeRenderContext : IRenderContext
    {
        public IRenderer Renderer { get; }
        public Matrix4x4 ViewMatrix { get; set; } = Matrix4x4.Identity;
        public Matrix4x4 ProjectionMatrix { get; set; } = Matrix4x4.Identity;
        public Vector4 ClearColor { get; set; } = new(0, 0, 0, 1);

        public FakeRenderContext(IRenderer renderer) => Renderer = renderer;
    }

    file sealed class FakeRenderManager : IRenderManagerContext
    {
        private readonly IRenderContext _context;

        public FakeRenderManager(IRenderContext context)
        {
            _context = context;
        }

        public bool ShouldClose => false;
        public bool CanRender => true;
        public bool IsInitialized => true;
        public int EndRenderCallCount { get; private set; }

        public void Initialize(int width, int height, string title) { }
        public void UpdateInput() { }
        public bool BeginRender() => true;
        public void EndRender() => EndRenderCallCount++;
        public void Clear(Vector4 clearColor) { }
        public void Present() { }

        public IRenderContext GetRenderContext() => _context;
        public bool TryGetRenderContext(out IRenderContext context)
        {
            context = _context;
            return true;
        }

        public void SetActiveCamera(ICamera camera) { }
        public bool TryGetActiveCamera(out ICamera camera)
        {
            camera = default!;
            return false;
        }

        public void Dispose() { }
    }

    file sealed class FakeRenderContextFactory : IRenderContextFactory
    {
        private readonly IRenderer _renderer;

        public FakeRenderContextFactory(IRenderer renderer) => _renderer = renderer;

        public IRenderContext Create() => new FakeRenderContext(_renderer);
    }

    file sealed class FakeRenderingSystem : IRenderingSystem
    {
        public bool RenderCalled { get; private set; }
        public Action? OverlayRendered { get; init; }
        public bool IsInitialized { get; private set; }

        public void Initialize(WorldManager worldManager)
        {
            IsInitialized = true;
        }

        public void Render(IRenderContext context)
        {
            RenderCalled = true;
        }

        public void RenderOverlay(IRenderContext context) => OverlayRendered?.Invoke();

        public void Update(float deltaTime) { }

        public void Dispose() { }
    }

    public class RenderPipelineTests
    {
        [Fact(DisplayName = "RenderPipeline uses ECS Camera view/projection matrices")]
        public void RenderPipeline_Uses_ECS_Camera_Matrices()
        {
            var world = new WorldManager(new SystemManager());
            var e = world.CreateEntity();
            var cam = new Camera
            {
                FieldOfView = MathF.PI / 3f,
                NearPlane = 0.5f,
                FarPlane = 500f,
                AspectRatio = 16f / 9f,
                IsOrthographic = false,
                Position = new Vector3(3, 4, 5),
                Target = new Vector3(0, 0, 0),
                Up = Vector3.UnitY
            };
            world.AddComponent(e, cam);
            
            var fakeRenderer = new FakeRenderer();
            var context = new FakeRenderContext(fakeRenderer);
            var renderManager = new FakeRenderManager(context);
            var renderingSystem = new FakeRenderingSystem();
            var logger = NullLogger<RenderPipeline>.Instance;

            var lightingSystem = new LightingSystem();
            lightingSystem.Initialize(world);
            var shadowRenderingSystem = new ShadowRenderingSystem();
            shadowRenderingSystem.Initialize(world);
            var shadowSettings = new ShadowSettings { Enabled = false };
            var postProcessStack = new PostProcessStack();
            var postProcessContext = new NullPostProcessCommandContext(context);

            var pipeline = new RenderPipeline(
                renderManager,
                renderingSystem,
                world,
                lightingSystem,
                shadowRenderingSystem,
                shadowSettings,
                postProcessStack,
                postProcessContext,
                logger);

            pipeline.RenderFrame();

            var expectedView = cam.GetViewMatrix();
            var expectedProj = cam.GetProjectionMatrix();

            Assert.True(fakeRenderer.LastViewMatrix.HasValue, "View matrix was not set on renderer");
            Assert.True(fakeRenderer.LastProjectionMatrix.HasValue, "Projection matrix was not set on renderer");

            Assert.True(MatricesEqual(expectedView, fakeRenderer.LastViewMatrix!.Value));
            Assert.True(MatricesEqual(expectedProj, fakeRenderer.LastProjectionMatrix!.Value));
            
            Assert.True(renderingSystem.RenderCalled);
        }

        [Fact(DisplayName = "RenderFrame gathers ECS lights and forwards them to the renderer before rendering")]
        public void RenderFrame_ForwardsGatheredLights_ToRenderer()
        {
            var world = new WorldManager(new SystemManager());
            var lightEntity = world.CreateEntity();
            var light = new DirectionalLight(new Vector3(0, -1, 0), new Vector3(1, 1, 1), intensity: 2f);
            world.AddComponent(lightEntity, light);

            var fakeRenderer = new FakeRenderer();
            var context = new FakeRenderContext(fakeRenderer);
            var renderManager = new FakeRenderManager(context);
            var renderingSystem = new FakeRenderingSystem();
            var logger = NullLogger<RenderPipeline>.Instance;

            var lightingSystem = new LightingSystem();
            lightingSystem.Initialize(world);
            var shadowRenderingSystem = new ShadowRenderingSystem();
            shadowRenderingSystem.Initialize(world);
            var shadowSettings = new ShadowSettings { Enabled = false };
            var postProcessStack = new PostProcessStack();
            var postProcessContext = new NullPostProcessCommandContext(context);

            var pipeline = new RenderPipeline(
                renderManager,
                renderingSystem,
                world,
                lightingSystem,
                shadowRenderingSystem,
                shadowSettings,
                postProcessStack,
                postProcessContext,
                logger);

            pipeline.RenderFrame();

            Assert.NotNull(fakeRenderer.LastLights);
            var forwardedLight = Assert.Single(fakeRenderer.LastLights!);
            Assert.Equal(LightType.Directional, forwardedLight.Type);
            Assert.Equal(2f, forwardedLight.Intensity);
        }

        [Fact(DisplayName = "RenderPipeline throws at construction when shadows are enabled but no IShadowRenderer is wired")]
        public void Construction_Throws_When_ShadowsEnabled_Without_ShadowRenderer()
        {
            var world = new WorldManager(new SystemManager());

            var lightingSystem = new LightingSystem();
            lightingSystem.Initialize(world);
            var shadowRenderingSystem = new ShadowRenderingSystem();
            shadowRenderingSystem.Initialize(world);

            var fakeRenderContext = new FakeRenderContext(new FakeRenderer());
            var fakeRenderManager = new FakeRenderManager(fakeRenderContext);

            Assert.Throws<InvalidOperationException>(() => new RenderPipeline(
                fakeRenderManager,
                new FakeRenderingSystem(), world,
                lightingSystem, shadowRenderingSystem,
                new ShadowSettings { Enabled = true },
                new PostProcessStack(), new NullPostProcessCommandContext(fakeRenderContext),
                NullLogger<RenderPipeline>.Instance));
        }

        [Fact(DisplayName = "RenderFrame runs the post-process pass through IPostProcessCommandContext when effects are enabled, and still balances EndRender")]
        public void RenderFrame_RunsPostProcessPass_When_EffectsEnabled_UsingHeadlessContext()
        {
            var world = new WorldManager(new SystemManager());

            var lightingSystem = new LightingSystem();
            lightingSystem.Initialize(world);
            var shadowRenderingSystem = new ShadowRenderingSystem();
            shadowRenderingSystem.Initialize(world);
            var postProcessStack = new PostProcessStack();
            postProcessStack.AddEffect(new ToneMappingEffect());
            var renderManager = new FakeRenderManager(new FakeRenderContext(new FakeRenderer()));
            var postProcessContext = new NullPostProcessCommandContext(new FakeRenderContext(new FakeRenderer()));

            var pipeline = new RenderPipeline(
                renderManager,
                new FakeRenderingSystem(), world,
                lightingSystem, shadowRenderingSystem,
                new ShadowSettings { Enabled = false },
                postProcessStack, postProcessContext, NullLogger<RenderPipeline>.Instance);

            pipeline.RenderFrame();

            Assert.Equal(1, postProcessContext.PrepareSceneSourceCallCount);
            Assert.Equal(1, postProcessContext.DrawCallCount);
            Assert.Equal(1, postProcessContext.ResolveToBackBufferCallCount);
            Assert.Equal(1, renderManager.EndRenderCallCount);
        }

        [Theory(DisplayName = "RenderFrame draws the overlay once, after the scene and any post-processing")]
        [InlineData(true, 1)]
        [InlineData(false, 0)]
        public void RenderFrame_DrawsOverlay_AfterPostProcessing(bool postProcessing, int expectedResolves)
        {
            using var world = new WorldManager(new SystemManager());
            var lightingSystem = new LightingSystem();
            lightingSystem.Initialize(world);
            var shadowRenderingSystem = new ShadowRenderingSystem();
            shadowRenderingSystem.Initialize(world);
            var postProcessStack = new PostProcessStack();
            if (postProcessing)
                postProcessStack.AddEffect(new ToneMappingEffect());
            var context = new FakeRenderContext(new FakeRenderer());
            var renderManager = new FakeRenderManager(context);
            var postProcessContext = new NullPostProcessCommandContext(context);
            var overlays = new List<(bool SceneDrawn, int Resolves, int EndedFrames)>();
            FakeRenderingSystem renderingSystem = null!;
            renderingSystem = new FakeRenderingSystem
            {
                OverlayRendered = () => overlays.Add((renderingSystem.RenderCalled,
                    postProcessContext.ResolveToBackBufferCallCount, renderManager.EndRenderCallCount))
            };

            var pipeline = new RenderPipeline(
                renderManager, renderingSystem, world,
                lightingSystem, shadowRenderingSystem,
                new ShadowSettings { Enabled = false },
                postProcessStack, postProcessContext, NullLogger<RenderPipeline>.Instance);

            pipeline.RenderFrame();

            Assert.Equal((true, expectedResolves, 0), Assert.Single(overlays));
        }

        [Theory(DisplayName = "RenderFrame runs no pass and does not end a frame that never started")]
        [InlineData(true, 1)]
        [InlineData(false, 0)]
        public void RenderFrame_RunsPasses_OnlyWhenFrameStarted(bool frameStarts, int expectedPasses)
        {
            var renderer = new FakeRenderer { FrameStart = () => frameStarts };
            var overlays = 0;
            var renderingSystem = new FakeRenderingSystem { OverlayRendered = () => overlays++ };
            var postProcessContext = new NullPostProcessCommandContext(new FakeRenderContext(renderer));

            CreatePipeline(renderer, renderingSystem, postProcessContext).RenderFrame();

            Assert.Equal(frameStarts, renderingSystem.RenderCalled);
            Assert.Equal(expectedPasses, postProcessContext.DrawCallCount);
            Assert.Equal(expectedPasses, overlays);
            Assert.Equal(expectedPasses, renderer.EndFrameCallCount);
        }

        [Fact(DisplayName = "RenderFrame reports a renderer that fails to begin a frame")]
        public void RenderFrame_Throws_WhenBeginFrameFails()
        {
            var renderer = new FakeRenderer { FrameStart = () => throw new InvalidOperationException("device lost") };
            var renderingSystem = new FakeRenderingSystem();
            var pipeline = CreatePipeline(renderer, renderingSystem,
                new NullPostProcessCommandContext(new FakeRenderContext(renderer)));

            Assert.Throws<InvalidOperationException>(pipeline.RenderFrame);
            Assert.False(renderingSystem.RenderCalled);
        }

        private static RenderPipeline CreatePipeline(IRenderer renderer, IRenderingSystem renderingSystem,
            NullPostProcessCommandContext postProcessContext)
        {
            var world = new WorldManager(new SystemManager());
            var lightingSystem = new LightingSystem();
            lightingSystem.Initialize(world);
            var shadowRenderingSystem = new ShadowRenderingSystem();
            shadowRenderingSystem.Initialize(world);
            var postProcessStack = new PostProcessStack();
            postProcessStack.AddEffect(new ToneMappingEffect());
            var renderManager = new RenderManager(renderer, new FakeRenderContextFactory(renderer),
                new RenderingSettings(), NullLogger<RenderManager>.Instance);
            renderManager.Initialize(1280, 720, "Test");

            return new RenderPipeline(renderManager, renderingSystem, world, lightingSystem, shadowRenderingSystem,
                new ShadowSettings { Enabled = false }, postProcessStack, postProcessContext,
                NullLogger<RenderPipeline>.Instance);
        }

        private static bool MatricesEqual(in Matrix4x4 a, in Matrix4x4 b, float eps = 1e-5f)
        {
            return MathF.Abs(a.M11 - b.M11) < eps &&
                   MathF.Abs(a.M12 - b.M12) < eps &&
                   MathF.Abs(a.M13 - b.M13) < eps &&
                   MathF.Abs(a.M14 - b.M14) < eps &&
                   MathF.Abs(a.M21 - b.M21) < eps &&
                   MathF.Abs(a.M22 - b.M22) < eps &&
                   MathF.Abs(a.M23 - b.M23) < eps &&
                   MathF.Abs(a.M24 - b.M24) < eps &&
                   MathF.Abs(a.M31 - b.M31) < eps &&
                   MathF.Abs(a.M32 - b.M32) < eps &&
                   MathF.Abs(a.M33 - b.M33) < eps &&
                   MathF.Abs(a.M34 - b.M34) < eps &&
                   MathF.Abs(a.M41 - b.M41) < eps &&
                   MathF.Abs(a.M42 - b.M42) < eps &&
                   MathF.Abs(a.M43 - b.M43) < eps &&
                   MathF.Abs(a.M44 - b.M44) < eps;
        }
    }
}
