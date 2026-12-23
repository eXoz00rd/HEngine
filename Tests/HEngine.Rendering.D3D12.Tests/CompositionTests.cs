using System.Linq;
using System.Numerics;
using HEngine.Assets.Assets;
using HEngine.Runtime.Configuration;
using HEngine.Runtime.Extensions;
using HEngine.Core.Managers;
using HEngine.Core.Rendering.Contracts;
using HEngine.Core.Rendering.Data;
using HEngine.Core.Systems;
using HEngine.Rendering;
using HEngine.Rendering.Configuration;
using HEngine.Rendering.Components;
using HEngine.Rendering.Contracts;
using HEngine.Rendering.Direct3D12.Extensions;
using HEngine.Rendering.Extensions;
using HEngine.Rendering.PostProcessing;
using HEngine.Rendering.Systems;
using HEngine.Rendering.Systems.Implementations;
using HEngine.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace HEngine.Rendering.D3D12.Tests
{
    public class CompositionTests
    {
        private static ServiceCollection BuildProductionServiceCollection(EngineConfiguration? config = null)
        {
            var services = new ServiceCollection();
            var configuration = config ?? new EngineConfiguration();

            services.AddHEngineRuntime(configuration);
            services.AddHEngineRendering(
                configuration.Rendering, configuration.PBR, configuration.Shadow, configuration.PostProcessing);
            services.AddHEngineRenderingD3D12();
            services.AddLogging(builder => builder.SetMinimumLevel(LogLevel.None));

            return services;
        }

        [Fact(DisplayName = "Production composition validates every constructor-injected registration in the graph without instantiating anything; factory-backed registrations are covered separately by the targeted resolve tests below")]
        public void Composition_Validates_Full_Service_Graph()
        {
            var services = BuildProductionServiceCollection();

            using var provider = services.BuildServiceProvider(
                new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        }

        [Fact(DisplayName = "Shadow settings resolved from DI reflect engine configuration, not a disabled fallback")]
        public void Composition_Resolves_ShadowSettings_From_EngineConfiguration()
        {
            var configuration = new EngineConfiguration
            {
                Shadow = new ShadowSettings { Enabled = true, Resolution = 4096, CascadeCount = 3 }
            };

            using var provider = BuildProductionServiceCollection(configuration).BuildServiceProvider();

            var shadowSettings = provider.GetRequiredService<ShadowSettings>();

            Assert.True(shadowSettings.Enabled);
            Assert.Equal(4096, shadowSettings.Resolution);
            Assert.Equal(3, shadowSettings.CascadeCount);
            Assert.Same(configuration.Shadow, shadowSettings);
        }

        [Fact(DisplayName = "PBR and post-processing configuration sections are registered in DI")]
        public void Composition_Resolves_Pbr_And_PostProcessing_Settings()
        {
            var configuration = new EngineConfiguration
            {
                PBR = new PbrSettings { Exposure = 2.5f },
                PostProcessing = new PostProcessingSettings { BloomIntensity = 3.0f }
            };

            using var provider = BuildProductionServiceCollection(configuration).BuildServiceProvider();

            var pbrSettings = provider.GetRequiredService<PbrSettings>();
            var postProcessingSettings = provider.GetRequiredService<PostProcessingSettings>();

            Assert.Same(configuration.PBR, pbrSettings);
            Assert.Same(configuration.PostProcessing, postProcessingSettings);
            Assert.Equal(2.5f, pbrSettings.Exposure);
            Assert.Equal(3.0f, postProcessingSettings.BloomIntensity);
        }

        [Fact(DisplayName = "LightingSystem is registered as an initialized singleton that can gather lights from the resolved WorldManager")]
        public void Composition_Resolves_Initialized_LightingSystem_Singleton()
        {
            using var provider = BuildProductionServiceCollection().BuildServiceProvider();

            var world = provider.GetRequiredService<WorldManager>();
            var entity = world.CreateEntity();
            world.AddComponent(entity, new DirectionalLight
            {
                Direction = new Vector3(0, -1, 0),
                Color = Vector3.One,
                Intensity = 1f
            });

            var lightingSystem = provider.GetRequiredService<LightingSystem>();
            lightingSystem.Update(0f);

            Assert.Equal(1, lightingSystem.LastLights.Length);
            Assert.Same(lightingSystem, provider.GetRequiredService<LightingSystem>());
        }

        [Fact(DisplayName = "ShadowRenderingSystem is registered as a shared singleton")]
        public void Composition_Resolves_ShadowRenderingSystem_As_Singleton()
        {
            using var provider = BuildProductionServiceCollection().BuildServiceProvider();

            var shadowRenderingSystemA = provider.GetRequiredService<ShadowRenderingSystem>();
            var shadowRenderingSystemB = provider.GetRequiredService<ShadowRenderingSystem>();

            Assert.Same(shadowRenderingSystemA, shadowRenderingSystemB);
        }

        [Fact(DisplayName = "PostProcessStack is registered in DI as a shared singleton")]
        public void Composition_Resolves_PostProcessStack_As_Singleton()
        {
            using var provider = BuildProductionServiceCollection().BuildServiceProvider();

            var stackA = provider.GetRequiredService<PostProcessStack>();
            var stackB = provider.GetRequiredService<PostProcessStack>();

            Assert.Same(stackA, stackB);
        }

        [Fact(DisplayName = "MaterialManager and ITextureManager are registered in DI as shared singletons (tracks #21's infrastructure step)")]
        public void Composition_Resolves_MaterialManager_And_TextureManager_As_Singletons()
        {
            using var provider = BuildProductionServiceCollection().BuildServiceProvider();

            var materialManagerA = provider.GetRequiredService<HEngine.Rendering.Managers.MaterialManager>();
            var materialManagerB = provider.GetRequiredService<HEngine.Rendering.Managers.MaterialManager>();
            var textureManagerA = provider.GetRequiredService<ITextureManager>();
            var textureManagerB = provider.GetRequiredService<ITextureManager>();

            Assert.Same(materialManagerA, materialManagerB);
            Assert.Same(textureManagerA, textureManagerB);
            Assert.IsType<HEngine.Rendering.Managers.TextureManager>(textureManagerA);
        }

        [Fact(DisplayName = "RenderTargetManager, DirectX12PostProcessPipelineManager and IPostProcessCommandContext are registered in DI as shared singletons (tracks #45)")]
        public void Composition_Resolves_PostProcessRedirect_Types_As_Singletons()
        {
            using var provider = BuildProductionServiceCollection().BuildServiceProvider();

            var renderTargetManagerA = provider.GetRequiredService<HEngine.Rendering.Managers.RenderTargetManager>();
            var renderTargetManagerB = provider.GetRequiredService<HEngine.Rendering.Managers.RenderTargetManager>();
            var pipelineManagerA = provider.GetRequiredService<HEngine.Rendering.Managers.DirectX12PostProcessPipelineManager>();
            var pipelineManagerB = provider.GetRequiredService<HEngine.Rendering.Managers.DirectX12PostProcessPipelineManager>();
            var postProcessContextA = provider.GetRequiredService<IPostProcessCommandContext>();
            var postProcessContextB = provider.GetRequiredService<IPostProcessCommandContext>();

            Assert.Same(renderTargetManagerA, renderTargetManagerB);
            Assert.Same(pipelineManagerA, pipelineManagerB);
            Assert.Same(postProcessContextA, postProcessContextB);
            Assert.IsType<DirectX12PostProcessCommandContext>(postProcessContextA);
            Assert.Same(postProcessContextA, provider.GetRequiredService<DirectX12PostProcessCommandContext>());
        }

        [Fact(DisplayName = "RenderManager is registered in DI as a shared singleton exposed through IRenderManager and IRenderManagerContext")]
        public void Composition_Resolves_RenderManager_As_Singleton_Across_Redirected_Interfaces()
        {
            using var provider = BuildProductionServiceCollection().BuildServiceProvider();

            var renderManager = provider.GetRequiredService<HEngine.Rendering.Managers.RenderManager>();
            var renderManagerAsInterface = provider.GetRequiredService<IRenderManager>();
            var renderManagerContext = provider.GetRequiredService<IRenderManagerContext>();

            Assert.Same(renderManager, renderManagerAsInterface);
            Assert.Same(renderManager, renderManagerContext);
        }

        [Fact(DisplayName = "Production composition resolves the real RenderPipeline/RenderingSystem implementations, not a test double")]
        public void Composition_Resolves_RenderPipeline_And_RenderingSystem_As_Concrete_Production_Types()
        {
            using var provider = BuildProductionServiceCollection().BuildServiceProvider();

            Assert.IsType<RenderPipeline>(provider.GetRequiredService<IRenderPipeline>());
            Assert.IsType<RenderingSystem>(provider.GetRequiredService<IRenderingSystem>());
        }

        [Fact(DisplayName = "Module systems are added to the production world, so the SystemManager driven by the game loop ticks them")]
        public void Composition_Adds_Module_Systems_To_The_World()
        {
            using var provider = BuildProductionServiceCollection().BuildServiceProvider();

            var world = provider.GetRequiredService<WorldManager>();

            Assert.True(world.HasSystem<FreeCameraSystem>());
            Assert.True(world.HasSystem<TransformHierarchySystem>());
            Assert.True(world.HasSystem<FrustumCullingSystem>());
            Assert.True(world.HasSystem<MeshAssetLoadingSystem>());
            Assert.Equal(4, provider.GetRequiredService<SystemManager>().GetSystemCount());
        }

        [Fact(DisplayName = "A mesh file imported through the production AssetManager is loaded by ticking the world")]
        public async Task Composition_Loads_Mesh_File_When_The_World_Ticks()
        {
            var meshPath = Path.Combine(Path.GetTempPath(), $"HEngineComposition_{Guid.NewGuid()}.mesh");
            var vertex = new Vertex3D(Vector3.Zero, Vector3.UnitY, Vector2.Zero, Vector4.One);
            SimpleMeshFormat.Save(meshPath, [vertex, vertex, vertex], [0, 1, 2]);

            try
            {
                using var provider = BuildProductionServiceCollection().BuildServiceProvider();
                var world = provider.GetRequiredService<WorldManager>();
                var assetManager = provider.GetRequiredService<AssetManager>();
                var entity = world.CreateEntity();
                world.AddComponent(entity, new MeshAsset(assetManager.Import(meshPath)));

                for (var i = 0; i < 100 && !world.GetComponent<MeshAsset>(entity).IsLoaded; i++)
                {
                    world.Update(0.016f);
                    await Task.Delay(20);
                }

                var asset = world.GetComponent<MeshAsset>(entity);
                Assert.Null(asset.ErrorMessage);
                Assert.True(asset.IsLoaded);
                Assert.Equal(3, asset.Vertices!.Length);
                Assert.Same(assetManager, provider.GetRequiredService<AssetManager>());
            }
            finally
            {
                File.Delete(meshPath);
            }
        }

        [Fact(DisplayName = "SceneSerializer and ComponentSerializerRegistry resolve from the production container as shared singletons")]
        public void Composition_Resolves_Serialization_Services_As_Singletons()
        {
            using var provider = BuildProductionServiceCollection().BuildServiceProvider();

            Assert.Same(provider.GetRequiredService<SceneSerializer>(), provider.GetRequiredService<SceneSerializer>());
            Assert.Same(
                provider.GetRequiredService<ComponentSerializerRegistry>(),
                provider.GetRequiredService<ComponentSerializerRegistry>());
        }

        [Fact(DisplayName = "Production composition fails to build when a required dependency's registration is removed")]
        public void Composition_Fails_When_A_Required_Registration_Is_Missing()
        {
            var services = BuildProductionServiceCollection();
            var shadowSettingsDescriptor = services.Single(d => d.ServiceType == typeof(ShadowSettings));
            services.Remove(shadowSettingsDescriptor);

            Assert.Throws<AggregateException>(() =>
                services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }));
        }

        [Fact(DisplayName = "Composition fails loudly when shadows are explicitly enabled but ShadowRenderingSystem has no IShadowRenderer wired (tracks #19's defensive guard)")]
        public void Composition_Throws_When_ShadowsEnabled_Without_ShadowRenderer()
        {
            var configuration = new EngineConfiguration
            {
                Shadow = new ShadowSettings { Enabled = true }
            };

            var services = BuildProductionServiceCollection(configuration);
            var shadowRenderingSystemDescriptor = services.Single(d => d.ServiceType == typeof(ShadowRenderingSystem));
            services.Remove(shadowRenderingSystemDescriptor);
            services.AddSingleton<ShadowRenderingSystem>(provider =>
            {
                var shadowRenderingSystem = new ShadowRenderingSystem();
                shadowRenderingSystem.Initialize(provider.GetRequiredService<WorldManager>());
                return shadowRenderingSystem;
            });

            using var provider = services.BuildServiceProvider();

            Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<IRenderPipeline>());
        }

        [Fact(DisplayName = "Shadows are enabled via configuration and a production IShadowRenderer is wired through DI composition (tracks #19's Definition of Done)")]
        public void Composition_ShadowsEnabled_RequireAWiredShadowRenderer()
        {
            var configuration = new EngineConfiguration
            {
                Shadow = new ShadowSettings { Enabled = true }
            };

            using var provider = BuildProductionServiceCollection(configuration).BuildServiceProvider();

            var shadowSettings = provider.GetRequiredService<ShadowSettings>();
            var shadowRenderingSystem = provider.GetRequiredService<ShadowRenderingSystem>();
            var shadowRenderer = provider.GetRequiredService<IShadowRenderer>();

            Assert.True(shadowSettings.Enabled);
            Assert.True(shadowRenderingSystem.HasShadowRenderer);
            Assert.IsType<HEngine.Rendering.Renderers.DirectX12ShadowRenderer>(shadowRenderer);
        }

        [Fact(DisplayName = "Bloom is enabled by default configuration but no post-process effect is registered in production yet — tracks #20",
            Skip = "Intentionally red until #20 registers a production bloom post-process effect; unskip as part of #20's Definition of Done")]
        public void Composition_BloomEnabledByDefault_RequiresARegisteredPostProcessEffect()
        {
            using var provider = BuildProductionServiceCollection().BuildServiceProvider();

            var postProcessingSettings = provider.GetRequiredService<PostProcessingSettings>();
            var postProcessStack = provider.GetRequiredService<PostProcessStack>();

            Assert.True(postProcessingSettings.EnableBloom);
            Assert.True(postProcessStack.EnabledEffectCount > 0);
        }
    }
}
