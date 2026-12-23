using HEngine.Assets.Assets;
using Microsoft.Extensions.DependencyInjection;

namespace HEngine.Assets.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddHEngineAssets(this IServiceCollection services)
    {
        services.AddSingleton<AssetManager>(_ => new AssetManager(LoadMeshFile));

        return services;
    }

    private static Task<LoadedMesh> LoadMeshFile(string path)
    {
        var (vertices, indices) = SimpleMeshFormat.Load(path);
        return Task.FromResult(new LoadedMesh(vertices, indices));
    }
}
